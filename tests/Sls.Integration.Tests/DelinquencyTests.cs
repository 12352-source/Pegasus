using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The nightly delinquency job: days and amount past due, and one late fee per missed installment (Q-113).</summary>
[Collection(DatabaseCollection.Name)]
public class DelinquencyTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>A $100-a-month loan, next due 2026-03-01 with a $10 partial payment, in a program with a 5% fee step at 30 days late.</summary>
    private Task<(int LoanId, string LoanNumber)> NewLoanAsync(decimal? lifetimeMaximum = null, decimal minimumPastDue = 0m, bool identityTheft = false, bool feeStep = true) =>
        fixture.AsUser(System, async (_, db) =>
        {
            var code = NewCode();
            var lender = new Lender { LenderCode = code, LenderName = "Delinquency test " + code };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Delinquency test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 5m, LateFeeType = LateFeeTypes.Percent, LateFeeValue = 5m, OnTimePaymentPercent = 90m,
                LateFeeLifetimeMaximum = lifetimeMaximum, MinimumPastDueAmount = minimumPastDue,
            };
            if (feeStep) program.DelinquencySteps.Add(new LoanProgramDelinquencyStep { DaysLate = 30, ActionCode = DelinquencyActionCodes.LateFee });
            var person = new Person
            {
                AccountNumber = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(), FirstName = "Dee", LastName = "Late" + code[..5],
                IdentityTheftStatus = identityTheft ? IdentityTheftStatuses.Claimed : IdentityTheftStatuses.None,
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 8_999_999)), SourceLoanId = "DEL-" + code, Lender = lender, Program = program,
                LoanStatus = LoanStatuses.Active, LoanStatusDate = D(1, 1), LoanOpenDate = D(1, 1), OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m,
                InterestStartDate = D(1, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 5m, NextPaymentDueDate = D(3, 1), PaymentDueDay = 1,
                PartialPaymentAmount = 10m,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(1, 1), FirstPaymentDueDate = D(3, 1) };
            db.AddRange(lender, program, person, loan, term, new LoanParty { Loan = loan, Person = person, Role = PartyRoles.Borrower, IdentityTheftAffected = identityTheft });
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return (loan.LoanId, loan.LoanNumber);
        });

    private Task<DelinquencySummary> RunAsync(string loanNumber, DateOnly asOf, bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DelinquencyService>().RunAsync(asOf, dryRun, [loanNumber]));

    private Task<Loan> LoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));
    private Task<List<LoanLateFee>> FeesAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.LoanLateFees.AsNoTracking().Where(f => f.LoanId == loanId).OrderBy(f => f.InstallmentDueDate).ToListAsync());

    [Fact]
    public async Task Each_missed_installment_is_charged_one_fee_once_it_is_30_days_late()
    {
        var (loanId, number) = await NewLoanAsync();

        // May 5: March is 65 days late, April 34, May 4. March's base is $100 − $10 partial; April's the full $100; May isn't 30 days late yet.
        var summary = await RunAsync(number, D(5, 5));
        Assert.Equal([(D(3, 1), 4.50m), (D(4, 1), 5.00m)], summary.Fees.Select(f => (f.InstallmentDueDate, f.Fee)));
        var loan = await LoanAsync(loanId);
        Assert.Equal((65, 290m, 9.50m), (loan.DaysPastDue, loan.AmountPastDue, loan.LateFeeAssessed));
        Assert.Equal(D(5, 5), loan.DateOfFirstDelinquency);
        var fees = await FeesAsync(loanId);
        Assert.Equal([90m, 100m], fees.Select(f => f.BaseAmount));
        Assert.Equal([10m, 0m], fees.Select(f => f.PartialDeducted));
        var journal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking()
            .Where(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.LateFee).ToListAsync());
        Assert.Equal(9.50m, journal.Sum(t => t.LateFeeChange));
        Assert.All(journal, t => Assert.NotNull(t.LoanLateFeeId));

        // Running again charges nothing more; a month later May's installment reaches 30 days late and is the only new fee.
        Assert.Empty((await RunAsync(number, D(5, 6))).Fees);
        var june = await RunAsync(number, D(6, 5));
        Assert.Equal([(D(5, 1), 5.00m)], june.Fees.Select(f => (f.InstallmentDueDate, f.Fee)));
        Assert.Equal(3, (await FeesAsync(loanId)).Count);
    }

    [Fact]
    public async Task A_dry_run_saves_nothing()
    {
        var (loanId, number) = await NewLoanAsync();
        var summary = await RunAsync(number, D(5, 5), dryRun: true);
        Assert.Equal(2, summary.Fees.Count);
        var loan = await LoanAsync(loanId);
        Assert.Equal((0, 0m, 0m), (loan.DaysPastDue, loan.AmountPastDue, loan.LateFeeAssessed));
        Assert.Empty(await FeesAsync(loanId));
    }

    [Fact]
    public async Task The_lifetime_cap_cuts_a_fee_and_a_fee_of_nothing_writes_no_journal_row()
    {
        var (loanId, number) = await NewLoanAsync(lifetimeMaximum: 6m);
        await RunAsync(number, D(5, 5)); // $4.50, then $5.00 cut to the $1.50 left
        Assert.Equal([4.50m, 1.50m], (await FeesAsync(loanId)).Select(f => f.FeeAmount));
        await RunAsync(number, D(6, 5)); // the cap is used up: May is recorded as charged, at $0
        var fees = await FeesAsync(loanId);
        Assert.Equal(0m, fees[^1].FeeAmount);
        Assert.Equal(6m, (await LoanAsync(loanId)).LateFeeAssessed);
        var rows = await fixture.AsUser(System, (_, db) => db.LoanTransactions.CountAsync(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.LateFee));
        Assert.Equal(2, rows);
    }

    [Fact]
    public async Task A_loan_at_or_below_the_minimum_past_due_amount_is_not_delinquent_and_gets_no_fee()
    {
        var (loanId, number) = await NewLoanAsync(minimumPastDue: 300m);
        var summary = await RunAsync(number, D(5, 5)); // $290 past due
        Assert.Equal((0, 0), (summary.DelinquentLoans, summary.Fees.Count));
        var loan = await LoanAsync(loanId);
        Assert.Equal((65, 290m, 0m, (DateOnly?)null), (loan.DaysPastDue, loan.AmountPastDue, loan.LateFeeAssessed, loan.DateOfFirstDelinquency));
    }

    [Fact]
    public async Task No_fee_is_charged_without_a_fee_step_or_during_an_identity_theft_claim()
    {
        var (noStepId, noStep) = await NewLoanAsync(feeStep: false);
        var (theftId, theft) = await NewLoanAsync(identityTheft: true);
        Assert.Empty((await RunAsync(noStep, D(5, 5))).Fees);
        Assert.Empty((await RunAsync(theft, D(5, 5))).Fees);
        Assert.Equal(65, (await LoanAsync(noStepId)).DaysPastDue);
        Assert.Empty(await FeesAsync(theftId));
        Assert.Equal(65, (await LoanAsync(theftId)).DaysPastDue); // still counted, just not charged
    }

    [Fact]
    public async Task Catching_up_clears_the_past_due_figures()
    {
        var (loanId, number) = await NewLoanAsync();
        await RunAsync(number, D(5, 5));
        await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == loanId);
            loan.NextPaymentDueDate = D(6, 1); // as if the borrower paid through May
            loan.PartialPaymentAmount = 0m;
            await db.SaveChangesAsync();
            return 0;
        });
        await RunAsync(number, D(5, 6));
        var loan = await LoanAsync(loanId);
        Assert.Equal((0, 0m, (DateOnly?)null), (loan.DaysPastDue, loan.AmountPastDue, loan.DateOfFirstDelinquency));
    }
}
