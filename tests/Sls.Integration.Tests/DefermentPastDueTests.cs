using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// Q-135 (2026-11-19): deferring a loan that is behind (its own permission), back-dating the start (its own permission), waiving the late fees,
/// cancelling the bills for the deferred due dates, and the maximum number of payments counting the ones that came due.
/// Uses the loan and helpers of <see cref="DefermentServiceTests"/>.
/// </summary>
public partial class DefermentServiceTests
{
    /// <summary>Makes the loan look behind, with two $5.00 late fees (the figures the delinquency job would have left).</summary>
    private async Task MakeBehindAsync(int loanId)
    {
        await fixture.AsUser(System, async db =>
        {
            var loan = await db.Loans.Include(l => l.Program).ThenInclude(p => p.DelinquencySteps).SingleAsync(l => l.LoanId == loanId);
            loan.AmountPastDue = 200m;
            loan.DaysPastDue = 35;
            loan.DateOfFirstDelinquency = Today.AddDays(-5);
            loan.PartialPaymentAmount = 30m;
            loan.LateFeeAssessed = 10m;
            var step = loan.Program.DelinquencySteps.Single();
            foreach (var due in new[] { new DateOnly(2026, 10, 15), new DateOnly(2026, 11, 15) })
                db.LoanLateFees.Add(new LoanLateFee
                {
                    LoanId = loanId, InstallmentDueDate = due, DelinquencyStepId = step.DelinquencyStepId, DaysLateWhenAssessed = 30, ScheduledPayment = 100m,
                    BaseAmount = 100m, FeeBeforeLimits = 5m, FeeAmount = 5m, AssessedDate = Today,
                });
            await db.SaveChangesAsync();
        });
    }

    private static int PaymentsDueThrough(DateOnly day) => Enumerable.Range(0, 240).Count(i => new DateOnly(2026, 10, 15).AddMonths(i) <= day);

    [Fact]
    public async Task A_loan_that_is_behind_can_be_deferred_with_its_permission_and_comes_out_not_behind_with_the_late_fees_still_owed()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s);
        await MakeBehindAsync(loanId);
        var without = await StaffAsync(pastDue: false);
        var staff = await StaffAsync();

        await Assert.ThrowsAsync<FieldPermissionException>(() => GrantAsync(without, loanId, s.TypeCode, D(3, 1)));
        Assert.Equal(LoanStatuses.Active, (await LoanAsync(loanId)).LoanStatus);

        var result = await As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), "Lost a job"));
        Assert.True(result.WasPastDue);
        Assert.Equal(0m, result.LateFeesWaived);
        var loan = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Deferred, 0, 0m, null, 0m), (loan.LoanStatus, loan.DaysPastDue, loan.AmountPastDue, loan.DateOfFirstDelinquency, loan.PartialPaymentAmount));
        Assert.Equal(10m, loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived); // the fees stay owed unless the person waives them
        // A payment that came due and was missed still uses one of the program's payments.
        Assert.Equal(PaymentsDueThrough(Today), Assert.Single(await TermsAsync(loanId)).NumberOfPayments);
        var deferment = await fixture.AsUser(System, (_, db) => db.LoanDeferments.AsNoTracking().SingleAsync(d => d.LoanId == loanId));
        Assert.Equal((true, false, 0m), (deferment.IsGrantedWhilePastDue, deferment.IsBackDated, deferment.LateFeesWaived));

        // When repayment resumes the loan starts clean and the maximum counts the payments that came due.
        await RunAsync(number, D(2, 5));
        await RunAsync(number, D(3, 2));
        var resumed = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Active, 0, 0m, 0m), (resumed.LoanStatus, resumed.DaysPastDue, resumed.AmountPastDue, resumed.PartialPaymentAmount));
        var terms = await TermsAsync(loanId);
        Assert.Equal(120 - PaymentsDueThrough(Today), terms[1].NumberOfPayments);
    }

    [Fact]
    public async Task Asking_to_waive_the_late_fees_waives_them_all_and_needs_the_waiver_permission()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        await MakeBehindAsync(loanId);
        var noWaive = await StaffAsync(waive: false);
        var staff = await StaffAsync();

        await Assert.ThrowsAsync<FieldPermissionException>(() => As(noWaive, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, null, waiveLateFees: true)));
        Assert.Equal(LoanStatuses.Active, (await LoanAsync(loanId)).LoanStatus); // nothing half-done

        var result = await As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, null, waiveLateFees: true));
        Assert.Equal(10m, result.LateFeesWaived);
        var loan = await LoanAsync(loanId);
        Assert.Equal((10m, LoanStatuses.Deferred), (loan.LateFeeWaived, loan.LoanStatus));
        Assert.Equal(0m, loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived);
        var (fees, journal, deferment) = await fixture.AsUser(System, async (_, db) => (
            await db.LoanLateFees.AsNoTracking().Where(f => f.LoanId == loanId).Select(f => f.WaivedAmount).ToListAsync(),
            await db.LoanTransactions.AsNoTracking().Where(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.FeeWaive).Select(t => t.LateFeeChange).ToListAsync(),
            await db.LoanDeferments.AsNoTracking().SingleAsync(d => d.LoanId == loanId)));
        Assert.Equal([5m, 5m], fees);
        Assert.Equal(-10m, journal.Sum());
        Assert.Equal(10m, deferment.LateFeesWaived);
    }

    [Fact]
    public async Task A_back_dated_deferment_needs_its_permission_stays_within_limits_and_counts_only_the_payments_before_the_start()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s); // payments due 2026-10-15 and 2026-11-15, both made
        var without = await StaffAsync(backDate: false);
        var staff = await StaffAsync();
        var start = new DateOnly(2026, 10, 20); // after the first installment, before the second

        await Assert.ThrowsAsync<FieldPermissionException>(() => As(without, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, start)));
        var early = await Assert.ThrowsAsync<ValidationException>(() => As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, new DateOnly(2026, 9, 1))));
        Assert.Contains("2026-09-15", early.Message); // the day the loan opened
        await Assert.ThrowsAsync<ValidationException>(() => As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, Today.AddDays(1)))); // not in the future

        var result = await As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, start));
        Assert.True(result.WasBackDated);
        var deferment = await fixture.AsUser(System, (_, db) => db.LoanDeferments.AsNoTracking().SingleAsync(d => d.LoanId == loanId));
        Assert.Equal((start, true), (deferment.StartDate, deferment.IsBackDated));
        Assert.Equal(1, Assert.Single(await TermsAsync(loanId)).NumberOfPayments); // the 11/15 installment is treated as never due

        await RunAsync(number, D(2, 5));
        Assert.Equal(119, (await TermsAsync(loanId))[1].NumberOfPayments); // 120 less the one payment that came due before the start
    }

    [Fact]
    public async Task Deferring_cancels_the_bill_for_the_deferred_due_date_and_leaves_the_borrowers_ach_alone()
    {
        var s = await NewProgramAsync(billing: true);
        var (loanId, _) = await RepayingLoanAsync(s); // next due 2026-12-15
        await fixture.AsUser(System, async db =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == loanId);
            (loan.PaymentMethod, loan.AchRoutingNumber, loan.AchAccountNumber) = (PaymentMethods.Ach, "021000021", [1, 2, 3]);
            await db.SaveChangesAsync();
        });
        Task<List<BillingStatement>> BillsAsync() => fixture.AsUser(System, (_, db) => db.BillingStatements.AsNoTracking().Include(b => b.Loans)
            .Where(b => b.Loans.Any(l => l.LoanId == loanId)).OrderBy(b => b.BillingStatementId).ToListAsync());
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RunAsync(new DateOnly(2026, 11, 24), false));
        var bill = Assert.Single(await BillsAsync());
        Assert.Equal(new DateOnly(2026, 12, 15), bill.DueDate);
        Assert.NotEqual(BillPrintStatuses.Cancelled, bill.PrintStatus);

        var staff = await StaffAsync();
        var result = await As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null));
        Assert.Equal((1, 0), (result.BillsCancelled, result.BillsLeft));
        bill = Assert.Single(await BillsAsync());
        Assert.Equal(BillPrintStatuses.Cancelled, bill.PrintStatus);
        Assert.All(bill.Loans, l => Assert.Null(l.DueDate));

        // No new bill while deferred, and the ACH set-up stays on the loan (paused by not being billed, not removed).
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RunAsync(new DateOnly(2026, 12, 10), false));
        Assert.Single(await BillsAsync());
        var loan = await LoanAsync(loanId);
        Assert.Equal((PaymentMethods.Ach, "021000021"), (loan.PaymentMethod, loan.AchRoutingNumber));
        var again = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RemakeAsync(bill.BillingStatementId, bill.RowVersion)));
        Assert.Contains("cancelled", again.Message);
    }
}
