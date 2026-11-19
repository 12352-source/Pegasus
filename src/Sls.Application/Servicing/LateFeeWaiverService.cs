using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

public sealed record WaiverLine(int WaiverId, byte[] RowVersion, decimal Amount, string Reason, DateOnly WaivedDate, string WaivedBy,
    bool IsReversed, DateOnly? ReversedDate, string? ReversalReason);

/// <summary>One missed installment's late fee, what has been waived of it, and its waivers (newest first).</summary>
public sealed record LateFeeLine(int LoanLateFeeId, byte[] RowVersion, DateOnly InstallmentDueDate, int DaysLateWhenAssessed, decimal FeeAmount,
    decimal WaivedAmount, IReadOnlyList<WaiverLine> Waivers, bool DuringScra = false)
{
    /// <summary>The most that can still be waived of this fee.</summary>
    public decimal Waivable => FeeAmount - WaivedAmount;
}

/// <param name="LateFeeBalance">What the borrower owes in late fees now: charged − paid − waived.</param>
public sealed record LateFeeSummary(IReadOnlyList<LateFeeLine> Fees, decimal LateFeeBalance);

/// <summary>
/// Late fee waivers (docs/02-data-model.md, "Late fee waivers", Q-34, Q-151): staff waive any amount up to what is owed on a missed
/// installment's fee, with a reason, and can undo it. A waiver is recorded, never an edit to the balance: it adds a waiver row, raises
/// the fee's and the loan's waived totals and writes a FEEWAIVE journal row, all in one save.
/// </summary>
public class LateFeeWaiverService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    public const int MaxReasonLength = 200;

    /// <summary>
    /// Waives everything still owed in late fees on a loan (what a deferment granted on a past-due loan can ask for, Q-135 b). Adds the waivers and the journal
    /// rows to <paramref name="db"/> without saving, so the caller's save is one transaction. Newest fees first (payments went to the oldest). Returns the amount waived.
    /// The caller checks the permission and allows <see cref="WaiverChanges"/>.
    /// </summary>
    internal static decimal WaiveAll(SlsDbContext db, Loan loan, IEnumerable<LoanLateFee> fees, DateOnly today, string reason)
    {
        var text = reason.Length > MaxReasonLength ? reason[..MaxReasonLength] : reason;
        var left = loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived;
        var total = 0m;
        foreach (var fee in fees.OrderByDescending(f => f.InstallmentDueDate).ThenByDescending(f => f.LoanLateFeeId))
        {
            var amount = Math.Min(fee.FeeAmount - fee.WaivedAmount, left);
            if (amount <= 0) continue;
            db.LoanLateFeeWaivers.Add(new LoanLateFeeWaiver { LoanLateFeeId = fee.LoanLateFeeId, Amount = amount, Reason = text, WaivedDate = today });
            fee.WaivedAmount += amount;
            loan.LateFeeWaived += amount;
            db.LoanTransactions.Add(Journal(loan.LoanId, -amount, today, fee, $"Waived: {text}"));
            left -= amount;
            total += amount;
        }
        if (total > 0) LoanTimeline.Add(db, loan, today, LoanEventTypes.FeeWaived, $"Late fees waived: {LoanTimeline.Money(total)}", text);
        return total;
    }

    internal static readonly FieldKey[] WaiverChanges =
    [
        new(nameof(Loan), nameof(Loan.LateFeeWaived)),
        new(nameof(LoanLateFee), nameof(LoanLateFee.WaivedAmount)),
        new(nameof(LoanLateFeeWaiver), nameof(LoanLateFeeWaiver.ReversedDate)),
        new(nameof(LoanLateFeeWaiver), nameof(LoanLateFeeWaiver.ReversalReason)),
        new(nameof(LoanTransaction), FieldCatalog.CreateField), // the journal row
    ];

    public async Task<LateFeeSummary> GetAsync(int loanId, CancellationToken ct = default)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).CanViewPage(DelinquencyActionService.PageName))
            throw new FieldPermissionException(["see late fees and waivers"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var balance = await db.Loans.AsNoTracking().Where(l => l.LoanId == loanId).Select(l => l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived).SingleOrDefaultAsync(ct);
        var fees = await db.LoanLateFees.AsNoTracking().Where(f => f.LoanId == loanId).OrderByDescending(f => f.InstallmentDueDate).ToListAsync(ct);
        var feeIds = fees.Select(f => f.LoanLateFeeId).ToList();
        var waivers = await db.LoanLateFeeWaivers.AsNoTracking().Where(w => feeIds.Contains(w.LoanLateFeeId)).OrderByDescending(w => w.LoanLateFeeWaiverId).ToListAsync(ct);
        var userIds = waivers.Select(w => w.CreatedByUserId).Distinct().ToList();
        var users = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        var benefits = (await db.LoanScraBenefits.AsNoTracking().Where(b => b.LoanId == loanId && !b.IsCancelled).Select(b => new { b.StartDate, b.EndDate }).ToListAsync(ct))
            .Select(b => (b.StartDate, b.EndDate)).ToList();
        return new LateFeeSummary([.. fees.Select(f => new LateFeeLine(f.LoanLateFeeId, f.RowVersion, f.InstallmentDueDate, f.DaysLateWhenAssessed, f.FeeAmount, f.WaivedAmount,
            [.. waivers.Where(w => w.LoanLateFeeId == f.LoanLateFeeId).Select(w => new WaiverLine(w.LoanLateFeeWaiverId, w.RowVersion, w.Amount, w.Reason, w.WaivedDate,
                users.GetValueOrDefault(w.CreatedByUserId) ?? "", w.IsReversed, w.ReversedDate, w.ReversalReason))], ScraBenefitRules.Covers(benefits, f.InstallmentDueDate)))], balance);
    }

    /// <summary>Waives <paramref name="amount"/> of one installment's late fee. Needs Loan Late Fee Waiver › Add new records (Q-34).</summary>
    public async Task WaiveAsync(int loanLateFeeId, byte[] feeRowVersion, decimal amount, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(LoanLateFeeWaiver))) throw new FieldPermissionException(["waive late fees (Loan Late Fee Waiver › Add new records)"]);
        var text = reason?.Trim() ?? "";
        var problems = new List<string>();
        if (text.Length == 0) problems.Add("Enter the reason for the waiver.");
        else if (text.Length > MaxReasonLength) problems.Add($"The reason can be at most {MaxReasonLength} characters.");
        if (amount <= 0) problems.Add("The amount to waive must be more than $0.00.");
        else if (decimal.Round(amount, 2) != amount) problems.Add("The amount can have at most 2 decimal places.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var fee = await db.LoanLateFees.SingleOrDefaultAsync(f => f.LoanLateFeeId == loanLateFeeId, ct) ?? throw new ValidationException("This late fee is no longer on file.");
        db.Entry(fee).Property(f => f.RowVersion).OriginalValue = feeRowVersion;
        var loan = await db.Loans.SingleAsync(l => l.LoanId == fee.LoanId, ct);
        var balance = loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived;
        if (amount > fee.FeeAmount - fee.WaivedAmount)
            throw new ValidationException($"Only {fee.FeeAmount - fee.WaivedAmount:C} of this fee is left to waive.");
        if (amount > balance)
            throw new ValidationException($"The loan owes only {Math.Max(0m, balance):C} in late fees now (the rest has been paid), so that is the most that can be waived.");

        var today = business.Today;
        db.LoanLateFeeWaivers.Add(new LoanLateFeeWaiver { LoanLateFeeId = fee.LoanLateFeeId, Amount = amount, Reason = text, WaivedDate = today });
        fee.WaivedAmount += amount;
        loan.LateFeeWaived += amount;
        db.LoanTransactions.Add(Journal(loan.LoanId, -amount, today, fee, $"Waived: {text}"));
        LoanTimeline.Add(db, loan, today, LoanEventTypes.FeeWaived, $"Late fee waived: {LoanTimeline.Money(amount)} of the {fee.InstallmentDueDate:yyyy-MM-dd} installment's fee", text);
        using (allowances.Allow(WaiverChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Undoes a waiver: the fee comes back. Needs Loan Late Fee Waiver › Is Reversed = U. A waiver is reversed once.</summary>
    public async Task ReverseAsync(int waiverId, byte[] waiverRowVersion, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanLateFeeWaiver), nameof(LoanLateFeeWaiver.IsReversed)))
            throw new FieldPermissionException(["undo late fee waivers (Loan Late Fee Waiver › Is Reversed)"]);
        var text = reason?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter the reason for undoing the waiver.");
        if (text.Length > MaxReasonLength) throw new ValidationException($"The reason can be at most {MaxReasonLength} characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var waiver = await db.LoanLateFeeWaivers.SingleOrDefaultAsync(w => w.LoanLateFeeWaiverId == waiverId, ct) ?? throw new ValidationException("This waiver is no longer on file.");
        if (waiver.IsReversed) throw new ValidationException("This waiver has already been undone.");
        db.Entry(waiver).Property(w => w.RowVersion).OriginalValue = waiverRowVersion;
        var fee = await db.LoanLateFees.SingleAsync(f => f.LoanLateFeeId == waiver.LoanLateFeeId, ct);
        var loan = await db.Loans.SingleAsync(l => l.LoanId == fee.LoanId, ct);

        var today = business.Today;
        (waiver.IsReversed, waiver.ReversedDate, waiver.ReversalReason) = (true, today, text);
        fee.WaivedAmount -= waiver.Amount;
        loan.LateFeeWaived -= waiver.Amount;
        db.LoanTransactions.Add(Journal(loan.LoanId, waiver.Amount, today, fee, $"Waiver undone: {text}"));
        LoanTimeline.Add(db, loan, today, LoanEventTypes.FeeCharged, $"Late fee waiver undone: {LoanTimeline.Money(waiver.Amount)} of the {fee.InstallmentDueDate:yyyy-MM-dd} installment's fee is owed again", text);
        using (allowances.Allow(WaiverChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    private static LoanTransaction Journal(int loanId, decimal change, DateOnly date, LoanLateFee fee, string note)
    {
        var text = $"{fee.InstallmentDueDate:yyyy-MM-dd} installment. {note}";
        return new LoanTransaction
        {
            LoanId = loanId, TransactionType = TransactionTypes.FeeWaive, LateFeeChange = change, EffectiveDate = date, LoanLateFeeId = fee.LoanLateFeeId,
            Note = text.Length > 200 ? text[..200] : text, // the journal's note holds 200 characters
        };
    }
}
