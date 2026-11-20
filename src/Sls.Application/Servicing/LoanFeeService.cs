using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>One waiver on a fee, as shown under it; staff with Loan Fee Waiver › Is Reversed can undo it once.</summary>
public sealed record FeeWaiverLine(int WaiverId, byte[] RowVersion, decimal Amount, string Reason, DateOnly WaivedDate, string WaivedBy, bool IsReversed, DateOnly? ReversedDate, string? ReversalReason);

public sealed record LoanFeeLine(int LoanFeeId, byte[] RowVersion, string FeeTypeCode, string Label, decimal Amount, decimal WaivedAmount, DateOnly EffectiveDate, string Reason, string ChargedBy, IReadOnlyList<FeeWaiverLine> Waivers)
{
    /// <summary>The most that can still be waived of this fee.</summary>
    public decimal Waivable => Amount - WaivedAmount;
}

/// <param name="ReturnedBalance">Returned payment fees owed now: charged − paid − waived.</param>
/// <param name="SkipTraceBalance">Skip tracing fees owed now.</param>
/// <param name="SkipTraceAmount">What a skip tracing fee would be on this loan now (the program's amount cut to its maximum); 0 when the program has it switched off.</param>
/// <param name="SkipTraceRefusal">Why a skip tracing fee can't be charged now (program off, SCRA benefit, identity theft claim, paid off), or null.</param>
public sealed record LoanFeeSummary(IReadOnlyList<LoanFeeLine> Fees, decimal ReturnedBalance, decimal SkipTraceBalance, decimal SkipTraceAmount, string? SkipTraceRefusal);

/// <summary>
/// Returned payment and skip tracing fees (docs/02-data-model.md, "LoanFee", R-86 – R-88, Q-137 – Q-139). Each type has its own balance on the loan (Q-138).
/// A fee is a recorded row: it raises the loan's assessed total, writes a FEE journal row and a timeline event in one save. A waiver raises the waived total
/// the same way and can be undone (ReverseAsync). Charging a returned payment fee comes with reversing a payment as Returned (step 2).
/// </summary>
public class LoanFeeService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, BusinessClock business)
{
    public const int MaxReasonLength = 500;

    /// <summary>The fee for a program's setting: its amount cut to the maximum, or 0 when the type is switched off.</summary>
    public static decimal AmountFor(string feeTypeCode, LoanProgram p) => feeTypeCode switch
    {
        LoanFeeTypes.Returned => p.ReturnedPaymentFeeEnabled ? Cut(p.ReturnedPaymentFeeAmount, p.ReturnedPaymentFeeMaximum) : 0m,
        LoanFeeTypes.SkipTrace => p.SkipTraceFeeEnabled ? Cut(p.SkipTraceFeeAmount, p.SkipTraceFeeMaximum) : 0m,
        _ => 0m,
    };

    private static decimal Cut(decimal amount, decimal? maximum) => maximum is { } max ? Math.Min(amount, max) : amount;

    internal static readonly FieldKey[] FeeChanges =
    [
        new(nameof(Loan), nameof(Loan.ReturnedFeeAssessed)), new(nameof(Loan), nameof(Loan.ReturnedFeeWaived)),
        new(nameof(Loan), nameof(Loan.SkipTraceFeeAssessed)), new(nameof(Loan), nameof(Loan.SkipTraceFeeWaived)),
        new(nameof(LoanFee), nameof(LoanFee.WaivedAmount)),
        new(nameof(LoanFeeWaiver), FieldCatalog.CreateField), // the waiver row
        new(nameof(LoanFeeWaiver), nameof(LoanFeeWaiver.ReversedDate)),
        new(nameof(LoanFeeWaiver), nameof(LoanFeeWaiver.ReversalReason)),
        new(nameof(LoanTransaction), FieldCatalog.CreateField), // the journal row
    ];

    public async Task<LoanFeeSummary> GetAsync(int loanId, CancellationToken ct = default)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).CanViewPage(DelinquencyActionService.PageName))
            throw new FieldPermissionException(["see fees"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.AsNoTracking().Include(l => l.Program).SingleOrDefaultAsync(l => l.LoanId == loanId, ct);
        if (loan is null) return new LoanFeeSummary([], 0m, 0m, 0m, null);
        var fees = await db.LoanFees.AsNoTracking().Where(f => f.LoanId == loanId).OrderByDescending(f => f.LoanFeeId).ToListAsync(ct);
        var feeIds = fees.Select(f => f.LoanFeeId).ToList();
        var waivers = await db.LoanFeeWaivers.AsNoTracking().Where(w => feeIds.Contains(w.LoanFeeId)).OrderByDescending(w => w.LoanFeeWaiverId).ToListAsync(ct);
        var userIds = fees.Select(f => f.CreatedByUserId).Concat(waivers.Select(w => w.CreatedByUserId)).Distinct().ToList();
        var users = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        var refusal = await SkipTraceRefusalAsync(db, loan, business.Today, ct);
        return new LoanFeeSummary(
            [.. fees.Select(f => new LoanFeeLine(f.LoanFeeId, f.RowVersion, f.FeeTypeCode, LoanFeeTypes.Label(f.FeeTypeCode), f.Amount, f.WaivedAmount, f.EffectiveDate, f.Reason,
                users.GetValueOrDefault(f.CreatedByUserId) ?? "",
                [.. waivers.Where(w => w.LoanFeeId == f.LoanFeeId).Select(w => new FeeWaiverLine(w.LoanFeeWaiverId, w.RowVersion, w.Amount, w.Reason, w.WaivedDate,
                    users.GetValueOrDefault(w.CreatedByUserId) ?? "", w.IsReversed, w.ReversedDate, w.ReversalReason))]))],
            loan.ReturnedFeeAssessed - loan.ReturnedFeePaid - loan.ReturnedFeeWaived,
            loan.SkipTraceFeeAssessed - loan.SkipTraceFeePaid - loan.SkipTraceFeeWaived,
            AmountFor(LoanFeeTypes.SkipTrace, loan.Program), refusal);
    }

    /// <summary>Why a skip tracing fee can't be charged to this loan today (Q-139e), or null when it can.</summary>
    private static async Task<string?> SkipTraceRefusalAsync(SlsDbContext db, Loan loan, DateOnly today, CancellationToken ct)
    {
        if (!loan.Program.SkipTraceFeeEnabled) return "This loan's program doesn't charge a skip tracing fee.";
        if (AmountFor(LoanFeeTypes.SkipTrace, loan.Program) <= 0m) return "This loan's program has no skip tracing fee amount set.";
        if (loan.LoanStatus == LoanStatuses.PaidOff) return "This loan is paid off.";
        var benefits = (await db.LoanScraBenefits.AsNoTracking().Where(b => b.LoanId == loan.LoanId && !b.IsCancelled).Select(b => new { b.StartDate, b.EndDate }).ToListAsync(ct))
            .Select(b => (b.StartDate, b.EndDate)).ToList();
        if (ScraBenefitRules.Covers(benefits, today)) return "The borrower is under SCRA protection, so no skip tracing fee can be charged.";
        if (await DelinquencyService.IdentityTheftHoldsAsync(db, loan.LoanId, ct)) return "The borrower has an identity theft claim on this loan, so no skip tracing fee can be charged.";
        return null;
    }

    /// <summary>Charges the program's skip tracing fee for the work of finding the borrower. Needs Loan Fee › Add new records and a note of what staff found (Q-139).</summary>
    public async Task ChargeSkipTraceAsync(int loanId, string? note, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(LoanFee))) throw new FieldPermissionException(["charge a skip tracing fee (Loan Fee › Add new records)"]);
        var text = note?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter what was found when looking for the borrower (returned mail, disconnected phone, no reply).");
        if (text.Length > MaxReasonLength) throw new ValidationException($"The note can be at most {MaxReasonLength} characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loan = await db.Loans.Include(l => l.Program).SingleOrDefaultAsync(l => l.LoanId == loanId, ct) ?? throw new ValidationException("This loan is no longer on file.");
        var today = business.Today;
        if (await SkipTraceRefusalAsync(db, loan, today, ct) is { } refusal) throw new ValidationException(refusal);

        Add(db, loan, LoanFeeTypes.SkipTrace, AmountFor(LoanFeeTypes.SkipTrace, loan.Program), today, text, paymentId: null);
        using (allowances.Allow(FeeChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>
    /// Adds a fee, its journal row and its timeline event to <paramref name="db"/> without saving, so the caller's save is one transaction.
    /// The caller checks the permission and allows <see cref="FeeChanges"/>.
    /// </summary>
    internal static LoanFee Add(SlsDbContext db, Loan loan, string feeTypeCode, decimal amount, DateOnly date, string reason, int? paymentId)
    {
        var fee = new LoanFee { LoanId = loan.LoanId, FeeTypeCode = feeTypeCode, Amount = amount, EffectiveDate = date, PaymentId = paymentId, Reason = reason };
        db.LoanFees.Add(fee);
        var tx = new LoanTransaction
        {
            LoanId = loan.LoanId, TransactionType = TransactionTypes.Fee, EffectiveDate = date, PaymentId = paymentId, LoanFee = fee,
            Note = Short($"{LoanFeeTypes.Label(feeTypeCode)}: {reason}"),
        };
        if (feeTypeCode == LoanFeeTypes.Returned) { loan.ReturnedFeeAssessed += amount; tx.ReturnedFeeChange = amount; }
        else { loan.SkipTraceFeeAssessed += amount; tx.SkipTraceFeeChange = amount; }
        db.LoanTransactions.Add(tx);
        LoanTimeline.Add(db, loan, date, LoanEventTypes.FeeCharged, $"{LoanFeeTypes.Label(feeTypeCode)} charged: {LoanTimeline.Money(amount)}", reason);
        return fee;
    }

    /// <summary>Waives <paramref name="amount"/> of a fee, with a reason (Q-34). Needs Loan Fee › Waived Amount = U. A waived amount is never charged again.</summary>
    public async Task WaiveAsync(int loanFeeId, byte[] feeRowVersion, decimal amount, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanFee), nameof(LoanFee.WaivedAmount))) throw new FieldPermissionException(["waive fees (Loan Fee › Waived Amount)"]);
        var text = reason?.Trim() ?? "";
        var problems = new List<string>();
        if (text.Length == 0) problems.Add("Enter the reason for the waiver.");
        else if (text.Length > MaxReasonLength) problems.Add($"The reason can be at most {MaxReasonLength} characters.");
        if (amount <= 0) problems.Add("The amount to waive must be more than $0.00.");
        else if (decimal.Round(amount, 2) != amount) problems.Add("The amount can have at most 2 decimal places.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var fee = await db.LoanFees.SingleOrDefaultAsync(f => f.LoanFeeId == loanFeeId, ct) ?? throw new ValidationException("This fee is no longer on file.");
        db.Entry(fee).Property(f => f.RowVersion).OriginalValue = feeRowVersion;
        var loan = await db.Loans.SingleAsync(l => l.LoanId == fee.LoanId, ct);
        var returned = fee.FeeTypeCode == LoanFeeTypes.Returned;
        var balance = returned
            ? loan.ReturnedFeeAssessed - loan.ReturnedFeePaid - loan.ReturnedFeeWaived
            : loan.SkipTraceFeeAssessed - loan.SkipTraceFeePaid - loan.SkipTraceFeeWaived;
        if (amount > fee.Amount - fee.WaivedAmount) throw new ValidationException($"Only {fee.Amount - fee.WaivedAmount:C} of this fee is left to waive.");
        if (amount > balance) throw new ValidationException($"The loan owes only {Math.Max(0m, balance):C} of this kind of fee now (the rest has been paid), so that is the most that can be waived.");

        var today = business.Today;
        db.LoanFeeWaivers.Add(new LoanFeeWaiver { LoanFeeId = fee.LoanFeeId, Amount = amount, Reason = text, WaivedDate = today });
        fee.WaivedAmount += amount;
        var tx = new LoanTransaction { LoanId = loan.LoanId, TransactionType = TransactionTypes.FeeWaive, EffectiveDate = today, LoanFee = fee, Note = Short($"Waived: {text}") };
        if (returned) { loan.ReturnedFeeWaived += amount; tx.ReturnedFeeChange = -amount; }
        else { loan.SkipTraceFeeWaived += amount; tx.SkipTraceFeeChange = -amount; }
        db.LoanTransactions.Add(tx);
        LoanTimeline.Add(db, loan, today, LoanEventTypes.FeeWaived, $"{LoanFeeTypes.Label(fee.FeeTypeCode)} waived: {LoanTimeline.Money(amount)}", text);
        using (allowances.Allow(FeeChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Undoes a waiver: the fee comes back. Needs Loan Fee Waiver › Is Reversed = U. A waiver is undone once.</summary>
    public async Task ReverseAsync(int waiverId, byte[] waiverRowVersion, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(LoanFeeWaiver), nameof(LoanFeeWaiver.IsReversed)))
            throw new FieldPermissionException(["undo fee waivers (Loan Fee Waiver › Is Reversed)"]);
        var text = reason?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter the reason for undoing the waiver.");
        if (text.Length > MaxReasonLength) throw new ValidationException($"The reason can be at most {MaxReasonLength} characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var waiver = await db.LoanFeeWaivers.SingleOrDefaultAsync(w => w.LoanFeeWaiverId == waiverId, ct) ?? throw new ValidationException("This waiver is no longer on file.");
        if (waiver.IsReversed) throw new ValidationException("This waiver has already been undone.");
        db.Entry(waiver).Property(w => w.RowVersion).OriginalValue = waiverRowVersion;
        var fee = await db.LoanFees.SingleAsync(f => f.LoanFeeId == waiver.LoanFeeId, ct);
        var loan = await db.Loans.SingleAsync(l => l.LoanId == fee.LoanId, ct);

        var today = business.Today;
        (waiver.IsReversed, waiver.ReversedDate, waiver.ReversalReason) = (true, today, text);
        fee.WaivedAmount -= waiver.Amount;
        var tx = new LoanTransaction { LoanId = loan.LoanId, TransactionType = TransactionTypes.FeeWaive, EffectiveDate = today, LoanFee = fee, Note = Short($"Waiver undone: {text}") };
        if (fee.FeeTypeCode == LoanFeeTypes.Returned) { loan.ReturnedFeeWaived -= waiver.Amount; tx.ReturnedFeeChange = waiver.Amount; }
        else { loan.SkipTraceFeeWaived -= waiver.Amount; tx.SkipTraceFeeChange = waiver.Amount; }
        db.LoanTransactions.Add(tx);
        LoanTimeline.Add(db, loan, today, LoanEventTypes.FeeCharged, $"{LoanFeeTypes.Label(fee.FeeTypeCode)} waiver undone: {LoanTimeline.Money(waiver.Amount)} is owed again", text);
        using (allowances.Allow(FeeChanges))
            await EntityEditing.SaveAsync(db, ct);
    }

    private static string Short(string text) => text.Length > 200 ? text[..200] : text; // the journal's note holds 200 characters
}
