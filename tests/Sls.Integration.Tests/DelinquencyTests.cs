using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Security;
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

    // ---- Late fee waivers (docs/02-data-model.md, "Late fee waivers"; Q-34, Q-151) ----

    private Task<int> AddWaiverStaffAsync(bool canWaive = true, bool canUndo = true, bool canView = true) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"waive-{Guid.NewGuid():N}@example.test", DisplayName = "Waiver test" };
        if (canView)
            foreach (var entity in new[] { nameof(LoanLateFee), nameof(LoanLateFeeWaiver), nameof(LoanDelinquencyAction) })
                user.FieldPermissions.AddRange(Sls.Application.Security.FieldCatalog.Find(entity)!.Fields
                    .Where(f => !(entity == nameof(LoanLateFeeWaiver) && ((f.Field == "_Create" && !canWaive) || (f.Field == nameof(LoanLateFeeWaiver.IsReversed) && !canUndo))))
                    .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> AsStaff<T>(int userId, Func<LateFeeWaiverService, Task<T>> action) =>
        fixture.AsUser(userId, (sp, _) => action(sp.GetRequiredService<LateFeeWaiverService>()));

    private Task WaiveAsync(int staff, LateFeeLine fee, decimal amount, string? reason) =>
        AsStaff(staff, async s => { await s.WaiveAsync(fee.LoanLateFeeId, fee.RowVersion, amount, reason); return 0; });

    private async Task<(int LoanId, string LoanNumber, int Staff)> LoanWithTwoFeesAsync(decimal? lifetimeMaximum = null)
    {
        var (loanId, number) = await NewLoanAsync(lifetimeMaximum: lifetimeMaximum);
        await RunAsync(number, D(5, 5)); // March's fee $4.50 and April's $5.00
        return (loanId, number, await AddWaiverStaffAsync());
    }

    [Fact]
    public async Task Waiving_part_of_a_fee_lowers_what_is_owed_and_is_recorded_with_the_reason()
    {
        var (loanId, _, staff) = await LoanWithTwoFeesAsync();
        var march = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.Single(f => f.InstallmentDueDate == D(3, 1));
        Assert.Equal((4.50m, 4.50m), (march.FeeAmount, march.Waivable));

        await WaiveAsync(staff, march, 2.00m, "Payment was misplaced");
        var loan = await LoanAsync(loanId);
        Assert.Equal((9.50m, 2.00m), (loan.LateFeeAssessed, loan.LateFeeWaived));
        var summary = await AsStaff(staff, s => s.GetAsync(loanId));
        Assert.Equal(7.50m, summary.LateFeeBalance); // assessed − paid − waived
        var line = summary.Fees.Single(f => f.InstallmentDueDate == D(3, 1));
        Assert.Equal((2.00m, 2.50m), (line.WaivedAmount, line.Waivable));
        var waiver = Assert.Single(line.Waivers);
        Assert.Equal(("Payment was misplaced", 2.00m, false), (waiver.Reason, waiver.Amount, waiver.IsReversed));

        var journal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking()
            .Where(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.FeeWaive).ToListAsync());
        var row = Assert.Single(journal);
        Assert.Equal((-2.00m, line.LoanLateFeeId), (row.LateFeeChange, row.LoanLateFeeId));
        Assert.Contains("Payment was misplaced", row.Note);

        // More than is left of the fee, no reason, or a bad amount are refused, and nothing changes.
        var tooMuch = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => WaiveAsync(staff, line, 3m, "x"));
        Assert.Contains("Only $2.50 of this fee is left", tooMuch.Message);
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => WaiveAsync(staff, line, 1m, " "));
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => WaiveAsync(staff, line, 0m, "x"));
        Assert.Equal(2.00m, (await LoanAsync(loanId)).LateFeeWaived);
    }

    [Fact]
    public async Task A_waiver_needs_its_own_permission_and_a_paid_fee_cannot_be_waived()
    {
        var (loanId, _, staff) = await LoanWithTwoFeesAsync();
        var viewer = await AddWaiverStaffAsync(canWaive: false, canUndo: false);
        var nobody = await AddWaiverStaffAsync(canView: false);
        var fee = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.First();

        Assert.Equal(2, (await AsStaff(viewer, s => s.GetAsync(loanId))).Fees.Count); // can see them
        await Assert.ThrowsAsync<FieldPermissionException>(() => WaiveAsync(viewer, fee, 1m, "x"));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(nobody, s => s.GetAsync(loanId)));

        // Payments pay late fees first, so once the borrower has paid them there is nothing left to waive.
        await fixture.AsUser(System, async (_, db) =>
        {
            (await db.Loans.SingleAsync(l => l.LoanId == loanId)).LateFeePaid = 9.50m;
            await db.SaveChangesAsync();
            return 0;
        });
        var fresh = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.First();
        var paid = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => WaiveAsync(staff, fresh, 1m, "x"));
        Assert.Contains("the rest has been paid", paid.Message);
    }

    [Fact]
    public async Task Undoing_a_waiver_puts_the_fee_back_once_and_needs_its_own_permission()
    {
        var (loanId, _, staff) = await LoanWithTwoFeesAsync();
        var noUndo = await AddWaiverStaffAsync(canUndo: false);
        var april = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.Single(f => f.InstallmentDueDate == D(4, 1));
        await WaiveAsync(staff, april, 5.00m, "Hardship");
        Assert.Equal(4.50m, (await AsStaff(staff, s => s.GetAsync(loanId))).LateFeeBalance);
        var waiver = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.Single(f => f.InstallmentDueDate == D(4, 1)).Waivers.Single();

        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(noUndo, async s => { await s.ReverseAsync(waiver.WaiverId, waiver.RowVersion, "Mistake"); return 0; }));
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => AsStaff(staff, async s => { await s.ReverseAsync(waiver.WaiverId, waiver.RowVersion, ""); return 0; }));
        await AsStaff(staff, async s => { await s.ReverseAsync(waiver.WaiverId, waiver.RowVersion, "Waived by mistake"); return 0; });

        var loan = await LoanAsync(loanId);
        Assert.Equal(0m, loan.LateFeeWaived);
        var summary = await AsStaff(staff, s => s.GetAsync(loanId));
        Assert.Equal(9.50m, summary.LateFeeBalance);
        var line = summary.Fees.Single(f => f.InstallmentDueDate == D(4, 1));
        Assert.Equal((0m, 5.00m), (line.WaivedAmount, line.Waivable));
        var undone = Assert.Single(line.Waivers);
        Assert.True(undone.IsReversed);
        Assert.Equal("Waived by mistake", undone.ReversalReason);
        var amounts = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking()
            .Where(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.FeeWaive).OrderBy(t => t.LoanTransactionId).Select(t => t.LateFeeChange).ToListAsync());
        Assert.Equal([-5.00m, 5.00m], amounts); // the journal nets to zero

        var again = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => AsStaff(staff, async s => { await s.ReverseAsync(waiver.WaiverId, waiver.RowVersion, "Again"); return 0; }));
        Assert.Contains("already been undone", again.Message);
    }

    [Fact]
    public async Task A_waived_fee_frees_room_under_the_lifetime_cap_but_that_payment_is_never_charged_again()
    {
        // A $10 cap: March $4.50 and April $5.00 use $9.50, leaving $0.50.
        var (loanId, number, staff) = await LoanWithTwoFeesAsync(lifetimeMaximum: 10m);
        var march = (await AsStaff(staff, s => s.GetAsync(loanId))).Fees.Single(f => f.InstallmentDueDate == D(3, 1));
        await WaiveAsync(staff, march, 4.50m, "Bank error");

        var june = await RunAsync(number, D(6, 5)); // May's installment reaches 30 days late
        Assert.Equal([(D(5, 1), 5.00m)], june.Fees.Select(f => (f.InstallmentDueDate, f.Fee))); // without the waiver it would be cut to $0.50
        var fees = await FeesAsync(loanId);
        Assert.Equal([D(3, 1), D(4, 1), D(5, 1)], fees.Select(f => f.InstallmentDueDate)); // March is not charged a second time
        Assert.Equal(4.50m, fees[0].WaivedAmount);
        var loan = await LoanAsync(loanId);
        Assert.Equal((14.50m, 4.50m), (loan.LateFeeAssessed, loan.LateFeeWaived));
    }
}
