using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Returned payment and skip tracing fees in payments (R-86 – R-88, Q-137, Q-138), step 2: the payment order, reversing a payment as Returned,
/// the payoff and the end-of-day check. The loan is $10,000 at 3.65%, so $1.00 of interest a day from 2026-07-01 (as in CashNonCashTests).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class PaymentFeeTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private async Task<(int LoanId, string ProgramCode)> CreateLoanAsync(decimal returnedFee = 15m, bool feeOn = true, decimal returnedOwed = 0m, decimal skipOwed = 0m)
    {
        var code = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Fee pay test " + code };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Fee pay test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 3.65m, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
                ReturnedPaymentFeeEnabled = feeOn, ReturnedPaymentFeeAmount = returnedFee,
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(1_000_000, 4_999_999)), SourceLoanId = "FEEPAY-" + code,
                Lender = lender, Program = program, LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15),
                OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m, InterestStartDate = D(7, 1), RateType = RateTypes.Fixed,
                CurrentInterestRate = 3.65m, NextPaymentDueDate = D(8, 1), PaymentDueDay = 1,
                ReturnedFeeAssessed = returnedOwed, SkipTraceFeeAssessed = skipOwed,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(8, 1) };
            db.AddRange(lender, program, loan, term);
            db.LoanTransactions.Add(new LoanTransaction { Loan = loan, TransactionType = TransactionTypes.Load, PrincipalChange = 10_000m, EffectiveDate = D(6, 15) });
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return (loan.LoanId, code);
        });
    }

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task AccrueAsync(DateOnly asOf) => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AccrualService>().RunAsync(asOf, dryRun: false));

    private async Task<int> PostAsync(int loanId, decimal amount, DateOnly effective, string? code = null)
    {
        var loan = await GetLoanAsync(loanId);
        return await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, effective, PaymentSources.Check, code));
    }

    private Task<Payment> PaymentAsync(int paymentId) => fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId));

    private async Task ReverseAsync(int paymentId, string? reason, bool chargeFee, int user = System)
    {
        var payment = await PaymentAsync(paymentId);
        await fixture.AsUser(user, async (sp, _) => { await sp.GetRequiredService<PaymentService>().ReverseAsync(paymentId, payment.RowVersion, reason, chargeFee); return 0; });
    }

    private Task<int> UserWithAsync(Func<CatalogField, bool> pick) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"payfee-{Guid.NewGuid():N}@example.test", DisplayName = "Payment fee test" };
        foreach (var entity in new[] { nameof(Payment), nameof(LoanFee) })
            user.FieldPermissions.AddRange(FieldCatalog.Find(entity)!.Fields.Where(pick).Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    [Fact]
    public async Task A_payment_pays_late_fees_then_returned_fees_then_skip_tracing_fees_then_interest_then_principal_and_a_reversal_puts_them_back()
    {
        var (loanId, _) = await CreateLoanAsync(returnedOwed: 20m, skipOwed: 30m);
        await AccrueAsync(D(7, 31));
        Assert.Equal(10_050m + 31m, await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PayoffAsync(loanId, D(8, 1)))); // the payoff includes both fee balances

        var id = await PostAsync(loanId, 100m, D(8, 1)); // $31 interest through Jul 31
        var payment = await PaymentAsync(id);
        Assert.Equal((0m, 20m, 30m, 31m, 19m, 100m), (payment.LateFeeAmount, payment.ReturnedFeeAmount, payment.SkipTraceFeeAmount, payment.InterestAmount, payment.PrincipalAmount, payment.TotalAmount));
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((20m, 30m, 9_981m), (loan.ReturnedFeePaid, loan.SkipTraceFeePaid, loan.PrincipalBalance));

        var journal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().SingleAsync(t => t.PaymentId == id && t.TransactionType == TransactionTypes.Payment));
        Assert.Equal((-19m, -31m, 0m, -20m, -30m), (journal.PrincipalChange, journal.InterestChange, journal.LateFeeChange, journal.ReturnedFeeChange, journal.SkipTraceFeeChange));

        await ReverseAsync(id, ReversalReasons.Error, chargeFee: false);
        loan = await GetLoanAsync(loanId);
        Assert.Equal((0m, 0m, 10_000m), (loan.ReturnedFeePaid, loan.SkipTraceFeePaid, loan.PrincipalBalance));
        Assert.Equal(ReversalReasons.Error, (await PaymentAsync(id)).ReversalReason);
        var reversal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().SingleAsync(t => t.PaymentId == id && t.TransactionType == TransactionTypes.Reversal));
        Assert.Equal((20m, 30m), (reversal.ReturnedFeeChange, reversal.SkipTraceFeeChange));
    }

    [Fact]
    public async Task A_loan_with_only_a_fee_left_is_not_paid_off_until_the_fee_is_paid()
    {
        var (loanId, _) = await CreateLoanAsync(returnedOwed: 20m);
        var principalOnly = "PO" + Guid.NewGuid().ToString("N")[..8];
        var interestOnly = "IO" + Guid.NewGuid().ToString("N")[..8];
        await fixture.AsUser(System, async db =>
        {
            db.PaymentApplicationCodes.AddRange(
                new PaymentApplicationCode { ApplicationCode = principalOnly, Description = "Principal", ApplicationMethod = ApplicationMethods.PrincipalOnly, AdvancesDueDate = false },
                new PaymentApplicationCode { ApplicationCode = interestOnly, Description = "Interest", ApplicationMethod = ApplicationMethods.InterestOnly, AdvancesDueDate = false });
            await db.SaveChangesAsync();
        });
        await AccrueAsync(D(7, 31));
        await PostAsync(loanId, 31m, D(8, 1), interestOnly);
        await PostAsync(loanId, 10_000m, D(8, 1), principalOnly);
        var left = await GetLoanAsync(loanId);
        Assert.Equal((0m, LoanStatuses.Active), (left.PrincipalBalance, left.LoanStatus)); // only the $20 fee is owed: not paid off
        await PostAsync(loanId, 20m, D(8, 1));
        var done = await GetLoanAsync(loanId);
        Assert.Equal((LoanStatuses.PaidOff, 20m), (done.LoanStatus, done.ReturnedFeePaid));
    }

    [Fact]
    public async Task Reversing_a_payment_as_returned_charges_the_programs_fee_once_in_the_same_save()
    {
        var (loanId, _) = await CreateLoanAsync(returnedFee: 15m);
        await AccrueAsync(D(7, 31));
        var id = await PostAsync(loanId, 100m, D(8, 1));

        // Not without the right reason, the permission, or a program that charges it.
        var staff = await UserWithAsync(f => true);
        await Assert.ThrowsAsync<ValidationException>(() => ReverseAsync(id, ReversalReasons.Error, chargeFee: true, staff));
        var noFeePermission = await UserWithAsync(f => f.Entity != nameof(LoanFee));
        await Assert.ThrowsAsync<FieldPermissionException>(() => ReverseAsync(id, ReversalReasons.Returned, chargeFee: true, noFeePermission));
        Assert.False((await PaymentAsync(id)).IsReversed); // nothing was saved by the refusals

        await ReverseAsync(id, ReversalReasons.Returned, chargeFee: true, staff);
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((15m, 0m), (loan.ReturnedFeeAssessed, loan.SkipTraceFeeAssessed));
        var payment = await PaymentAsync(id);
        Assert.Equal((true, ReversalReasons.Returned), (payment.IsReversed, payment.ReversalReason));
        var fee = await fixture.AsUser(System, (_, db) => db.LoanFees.AsNoTracking().SingleAsync(f => f.LoanId == loanId));
        Assert.Equal((LoanFeeTypes.Returned, 15m, id), (fee.FeeTypeCode, fee.Amount, fee.PaymentId));
        Assert.Contains(await fixture.AsUser(System, (_, db) => db.LoanEvents.AsNoTracking().Where(e => e.LoanId == loanId).ToListAsync()), e => e.EventType == LoanEventTypes.FeeCharged);

        // A payment already reversed can't be reversed (and so charged) again.
        await Assert.ThrowsAsync<ValidationException>(() => ReverseAsync(id, ReversalReasons.Returned, chargeFee: true, staff));
        Assert.Equal(15m, (await GetLoanAsync(loanId)).ReturnedFeeAssessed);
    }

    [Fact]
    public async Task The_returned_fee_is_refused_when_the_program_has_it_off_and_reversal_without_the_fee_still_works()
    {
        var (loanId, _) = await CreateLoanAsync(feeOn: false);
        await AccrueAsync(D(7, 31));
        var id = await PostAsync(loanId, 100m, D(8, 1));
        await Assert.ThrowsAsync<ValidationException>(() => ReverseAsync(id, ReversalReasons.Returned, chargeFee: true));
        await ReverseAsync(id, ReversalReasons.Returned, chargeFee: false); // the reason is recorded, no fee
        Assert.Equal((0m, ReversalReasons.Returned), ((await GetLoanAsync(loanId)).ReturnedFeeAssessed, (await PaymentAsync(id)).ReversalReason));
        Assert.Equal(ReversalReasons.Other, await ReverseDefaultAsync(loanId)); // no reason given = Other
    }

    private async Task<string?> ReverseDefaultAsync(int loanId)
    {
        var id = await PostAsync(loanId, 50m, D(8, 2));
        await ReverseAsync(id, reason: null, chargeFee: false);
        return (await PaymentAsync(id)).ReversalReason;
    }

    [Fact]
    public async Task End_of_day_checks_the_fee_balances_too()
    {
        var (loanId, _) = await CreateLoanAsync(returnedOwed: 0m);
        var day = (await fixture.AsUser(System, (_, db) => db.CashNonCashRuns.MaxAsync(r => (DateOnly?)r.BusinessDate)))?.AddDays(1) ?? new DateOnly(2030, 1, 1);
        Task<EndOfDayResult> Run(DateOnly d) => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<EndOfDayService>().RunAsync(d, d.ToDateTime(TimeOnly.MinValue).AddDays(1)));
        await Run(day); // baseline

        // A charge, a payment that pays part of it and a reversal all have journal rows: no advice.
        await AccrueAsync(D(7, 31));
        var first = await PostAsync(loanId, 100m, D(8, 1));
        await ReverseAsync(first, ReversalReasons.Returned, chargeFee: true);
        var clean = await Run(day.AddDays(1));
        Assert.Empty(await fixture.AsUser(System, (_, db) => db.CashNonCashAdvices.AsNoTracking().Where(a => a.CashNonCashRunId == clean.CashNonCashRunId && a.LoanId == loanId).ToListAsync()));
        var snapshot = await fixture.AsUser(System, (_, db) => db.LoanBalanceSnapshots.AsNoTracking().SingleAsync(s => s.BusinessDate == day.AddDays(1) && s.LoanId == loanId));
        Assert.Equal((15m, 0m), (snapshot.ReturnedFeeBalance, snapshot.SkipTraceFeeBalance));

        // A fee balance changed straight in the database, with no journal row, is flagged.
        await fixture.AsUser(System, async db => { (await db.Loans.SingleAsync(l => l.LoanId == loanId)).SkipTraceFeeAssessed += 25m; await db.SaveChangesAsync(); });
        var bad = await Run(day.AddDays(2));
        var advices = await fixture.AsUser(System, (_, db) => db.CashNonCashAdvices.AsNoTracking().Where(a => a.CashNonCashRunId == bad.CashNonCashRunId && a.LoanId == loanId).ToListAsync());
        var advice = Assert.Single(advices);
        Assert.Equal((BalanceNames.SkipTraceFee, 25m), (advice.Balance, advice.BalanceChange));
    }
}
