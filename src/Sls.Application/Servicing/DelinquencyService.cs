using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record LateFeeCharged(string LoanNumber, DateOnly InstallmentDueDate, int DaysLate, decimal Fee);

public sealed record DelinquencySummary(
    DateOnly AsOf, bool DryRun, int LoansChecked, int DelinquentLoans, IReadOnlyList<LateFeeCharged> Fees, IReadOnlyList<(string Loan, string Problem)> Failures)
{
    public decimal TotalFees => Fees.Sum(f => f.Fee);
}

/// <summary>
/// The nightly delinquency job (Phase 7, docs/02-data-model.md "LoanDelinquencyAction" and "LoanLateFee"). For every active loan it
/// brings <c>DaysPastDue</c>, <c>AmountPastDue</c> and <c>DateOfFirstDelinquency</c> up to date from the payment schedule, and charges the
/// late fee: <b>one per missed installment</b>, once that installment's own days late reach the program's fee step (Q-113, Q-126).
/// Not built yet: the late schedule's emails, calls and letters (Q-86, Q-87). Safe to rerun: an installment already charged
/// is never charged again. Each loan is saved on its own, so one failing loan doesn't stop the rest. Runs as SYSTEM.
/// </summary>
public class DelinquencyService(IDbContextFactory<SlsDbContext> dbFactory)
{
    /// <param name="onlyLoanNumbers">Limits the run to these loans (a check of one loan, or a test); null = every active loan.</param>
    public async Task<DelinquencySummary> RunAsync(DateOnly asOf, bool dryRun, IReadOnlyCollection<string>? onlyLoanNumbers = null, CancellationToken ct = default)
    {
        List<int> loanIds;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            loanIds = await db.Loans.AsNoTracking().Where(l => l.LoanStatus == LoanStatuses.Active && (onlyLoanNumbers == null || onlyLoanNumbers.Contains(l.LoanNumber))).OrderBy(l => l.LoanId).Select(l => l.LoanId).ToListAsync(ct);

        var fees = new List<LateFeeCharged>();
        var failures = new List<(string, string)>();
        var delinquent = 0;
        foreach (var loanId in loanIds)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var loanNumber = loanId.ToString();
            try
            {
                var result = await CheckLoanAsync(db, loanId, asOf, dryRun, ct);
                if (result is null) continue;
                loanNumber = result.LoanNumber;
                if (result.Delinquent) delinquent++;
                fees.AddRange(result.Fees);
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException)
            {
                failures.Add((loanNumber, ex is ValidationException ? ex.Message : "changed by someone else during the run"));
            }
        }
        return new DelinquencySummary(asOf, dryRun, loanIds.Count, delinquent, fees, failures);
    }

    private sealed record LoanResult(string LoanNumber, bool Delinquent, List<LateFeeCharged> Fees);

    private static async Task<LoanResult?> CheckLoanAsync(SlsDbContext db, int loanId, DateOnly asOf, bool dryRun, CancellationToken ct)
    {
        var loan = await db.Loans.Include(l => l.PaymentTerms).SingleOrDefaultAsync(l => l.LoanId == loanId && l.LoanStatus == LoanStatuses.Active, ct);
        if (loan is null) return null;
        var program = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == loan.LoanTypeCode, ct);
        var steps = await db.LoanProgramDelinquencySteps.AsNoTracking().Where(s => s.LoanTypeCode == loan.LoanTypeCode && s.IsActive).ToListAsync(ct);

        var schedule = RepaymentSchedule.Build(loan.PaymentTerms.Select(TermPlan.Step));
        var pastDue = DelinquencyRules.Compute(schedule, loan.NextPaymentDueDate, loan.PartialPaymentAmount, asOf);
        var delinquent = DelinquencyRules.IsDelinquent(pastDue, program.MinimumPastDueAmount);

        loan.DaysPastDue = pastDue.Days;
        loan.AmountPastDue = pastDue.Amount;
        loan.DateOfFirstDelinquency = DelinquencyRules.FirstDelinquency(
            loan.DateOfFirstDelinquency, delinquent, pastDue.Days, steps.Count > 0 ? steps.Min(s => s.DaysLate) : null, asOf);

        var charged = new List<LateFeeCharged>();
        var newFees = new List<LoanLateFee>();
        var feeStep = steps.Where(s => s.ActionCode == DelinquencyActionCodes.LateFee).OrderBy(s => s.DaysLate).FirstOrDefault();
        if (delinquent && feeStep is not null && program.LateFeeType != LateFeeTypes.None && !await IdentityTheftHoldsAsync(db, loanId, ct))
        {
            var done = (await db.LoanLateFees.AsNoTracking().Where(f => f.LoanId == loanId).Select(f => f.InstallmentDueDate).ToListAsync(ct)).ToHashSet();
            foreach (var missed in pastDue.Missed) // oldest first: the oldest gets the partial payment taken off its base (Q-113)
            {
                var daysLate = asOf.DayNumber - missed.DueDate.DayNumber;
                if (daysLate < feeStep.DaysLate || done.Contains(missed.DueDate)) continue;
                var partial = missed.DueDate == loan.NextPaymentDueDate ? Math.Max(0m, loan.PartialPaymentAmount) : 0m;
                var fee = LateFeeRules.Compute(program.LateFeeType, program.LateFeeValue, program.LateFeeMinimum, program.LateFeeMaximum,
                    program.LateFeeLifetimeMaximum, loan.LateFeeAssessed, missed.Scheduled, partial);
                newFees.Add(new LoanLateFee
                {
                    LoanId = loanId, InstallmentDueDate = missed.DueDate, DelinquencyStepId = feeStep.DelinquencyStepId, DaysLateWhenAssessed = daysLate,
                    ScheduledPayment = missed.Scheduled, PartialDeducted = partial, BaseAmount = fee.Base, FeeBeforeLimits = fee.BeforeLimits,
                    FeeAmount = fee.Charged, AssessedDate = asOf,
                });
                loan.LateFeeAssessed += fee.Charged;
                charged.Add(new LateFeeCharged(loan.LoanNumber, missed.DueDate, daysLate, fee.Charged));
            }
        }

        if (!dryRun)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.LoanLateFees.AddRange(newFees);
            await db.SaveChangesAsync(ct); // gives each fee its id, which the journal row points at
            foreach (var fee in newFees.Where(f => f.FeeAmount != 0m)) // no journal row when the lifetime cap is used up (Q-113)
                db.LoanTransactions.Add(new LoanTransaction
                {
                    LoanId = loanId, TransactionType = TransactionTypes.LateFee, LateFeeChange = fee.FeeAmount, EffectiveDate = asOf,
                    LoanLateFeeId = fee.LoanLateFeeId, Note = $"Late fee for the {fee.InstallmentDueDate:yyyy-MM-dd} installment",
                });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return new LoanResult(loan.LoanNumber, delinquent, charged);
    }

    /// <summary>While the borrower's identity theft claim is open or confirmed and covers this loan, nothing is collected on it (Q-78).</summary>
    private static Task<bool> IdentityTheftHoldsAsync(SlsDbContext db, int loanId, CancellationToken ct) =>
        db.LoanParties.AsNoTracking().AnyAsync(p => p.LoanId == loanId && p.IdentityTheftAffected
            && (p.Person.IdentityTheftStatus == IdentityTheftStatuses.Claimed || p.Person.IdentityTheftStatus == IdentityTheftStatuses.Confirmed), ct);
}
