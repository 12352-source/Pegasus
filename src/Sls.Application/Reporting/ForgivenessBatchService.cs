using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <summary>How much to forgive on one loan of a batch, or why it is left out. Used when the list is saved and again when it is submitted.</summary>
public sealed record ForgivenessPlan(decimal Amount, string? SkipReason, string? Note);

public sealed record ForgivenessBatchLine(
    int ForgivenessBatchLoanId, int LoanId, string LoanNumber, string? BorrowerName, string? BorrowerAccountNumber, decimal OriginalAmount, decimal BalanceAtSave,
    decimal PlannedAmount, string Status, string? SkipReason, string? Note, int? PaymentId, byte[] RowVersion);

public sealed record ForgivenessBatchSummary(
    int ForgivenessBatchId, byte[] RowVersion, string LoanTypeCode, string ProgramName, string Method, decimal? Percent, decimal? AmountPerLoan, string Status,
    int LoanCount, int SkippedCount, decimal TotalAmount, string? Reason, string FilterText, string SavedBy, DateTime SavedAt, string? SubmittedBy, DateTime? SubmittedAt,
    DateTime? PostedAt, string? ReversedBy = null, DateTime? ReversedAt = null, string? ReversalReason = null)
{
    /// <summary>"10% of the original amount" or "$250.00 on each loan".</summary>
    public string Rule => Method == ForgivenessMethods.Percent
        ? $"{Percent?.ToString("0.######", CultureInfo.InvariantCulture)}% of the original amount"
        : $"{AmountPerLoan?.ToString("C", CultureInfo.GetCultureInfo("en-US"))} on each loan";
}

public sealed record ForgivenessBatchDetail(ForgivenessBatchSummary Batch, IReadOnlyList<ForgivenessBatchLine> Lines, bool CanSubmit, bool CanReverse = false);

/// <summary>What reversing a batch (or one loan of it) did. <paramref name="Problems"/> lists the loans that could not be reversed and why; they stay forgiven.</summary>
public sealed record ForgivenessReversalResult(int Reversed, IReadOnlyList<string> Problems, bool BatchReversed);

/// <summary>
/// Forgiveness batches (R-123, docs/02 "Forgiveness methods, the query, batches and reversal"): the list made from the Forgiveness Query is saved with each loan's
/// amount, shown as a preview, and then submitted by a person who has the permission. Submitting is logged and needs no second person. The nightly job (a later
/// slice) posts exactly the saved list. A saved list that is not wanted is discarded, never deleted.
/// </summary>
public class ForgivenessBatchService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser,
    BusinessClock business, ForgivenessQueryService query, PaymentService payments)
{
    public const int MaxReasonLength = 200;

    /// <summary>
    /// What to forgive on one loan (R-118, R-119). A paid off or closed loan, or one that owes nothing, is left out. A fixed amount larger than the balance is left out.
    /// A percentage is of the original principal amount, rounded to the cent, and cut to the balance when it would be more than is owed.
    /// </summary>
    public static ForgivenessPlan Plan(string method, decimal? amountPerLoan, decimal? percent, decimal originalAmount, decimal currentBalance, string loanStatus)
    {
        if (loanStatus is not (LoanStatuses.Active or LoanStatuses.Deferred)) return new(0m, "The loan is paid off or closed", null);
        if (currentBalance <= 0m) return new(0m, "The loan owes nothing", null);
        if (method == ForgivenessMethods.Fixed)
        {
            var amount = amountPerLoan ?? 0m;
            return amount <= 0m ? new(0m, "No amount was chosen", null)
                : amount > currentBalance ? new(0m, $"The loan owes {currentBalance.ToString("C", CultureInfo.GetCultureInfo("en-US"))}, less than the amount", null)
                : new(amount, null, null);
        }
        var planned = decimal.Round(originalAmount * (percent ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero);
        return planned <= 0m ? new(0m, "The percentage comes to less than a cent", null)
            : planned > currentBalance ? new(currentBalance, null, "Reduced to the current balance")
            : new(planned, null, null);
    }

    public async Task<bool> CanViewAsync(CancellationToken ct = default) => (await permissions.GetForCurrentUserAsync(ct)).CanViewPage(FieldCatalog.ForgivenessBatchesPage);

    /// <summary>Whether this person may save a list from the query as a batch: Forgiveness Batch › Add new records, and the query itself.</summary>
    public async Task<bool> CanSaveAsync(CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        return set.CanCreate(nameof(ForgivenessBatch)) && ForgivenessQueryService.CanView(set);
    }

    /// <summary>The method a loan type's program forgives by, or null when there is no such program.</summary>
    public async Task<string?> MethodOfAsync(string loanTypeCode, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanPrograms.AsNoTracking().Where(p => p.LoanTypeCode == loanTypeCode).Select(p => p.ForgivenessMethod).FirstOrDefaultAsync(ct);
    }

    // ---- saving the list ----
    /// <summary>Why a program's forgiveness can't be posted, or null: its forgiveness payment code must be set, active and marked Forgiveness (R-120).</summary>
    public async Task<string?> ProgramCodeProblemAsync(string loanTypeCode, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var code = await db.LoanPrograms.AsNoTracking().Where(p => p.LoanTypeCode == loanTypeCode).Select(p => p.ForgivenessPaymentCode).FirstOrDefaultAsync(ct);
        if (code is null) return "This program has no forgiveness payment code. Choose one on the Loan Programs page, so a batch can be posted.";
        return await db.PaymentApplicationCodes.AsNoTracking().AnyAsync(c => c.ApplicationCode == code && c.IsForgiveness && c.IsActive, ct)
            ? null : $"The program's forgiveness payment code {code} isn't an active code marked Forgiveness. Fix it on the Payment Codes or Loan Programs page.";
    }


    /// <summary>
    /// Saves the loans the query finds as a batch, each with what will be forgiven. The filter must name one loan type, because a batch is for one program and one method.
    /// The program's method decides what is given: an <paramref name="amountPerLoan"/> for a fixed batch, a <paramref name="percent"/> of the original amount for a percentage one.
    /// Returns the new batch's number. Nothing is forgiven until it is submitted.
    /// </summary>
    public async Task<int> SaveFromQueryAsync(ForgivenessQueryFilter filter, decimal? amountPerLoan, decimal? percent, string? reason, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanCreate(nameof(ForgivenessBatch))) throw new FieldPermissionException(["save forgiveness batches (Forgiveness Batch › Add new records)"]);
        if (string.IsNullOrEmpty(filter.LoanTypeCode)) throw new ValidationException("Choose one loan type first: a batch is for one loan program.");
        var text = reason?.Trim();
        if (text is { Length: > MaxReasonLength }) throw new ValidationException($"The reason can be at most {MaxReasonLength} characters.");

        var method = await MethodOfAsync(filter.LoanTypeCode, ct) ?? throw new ValidationException("This loan type has no program.");
        if (method is not (ForgivenessMethods.Fixed or ForgivenessMethods.Percent))
            throw new ValidationException($"This program's forgiveness method is \"{ForgivenessMethods.Describe(method)}\". Only a fixed amount or a percentage can be done as a batch. Change it on the Loan Programs page.");
        if (method == ForgivenessMethods.Fixed)
        {
            if (amountPerLoan is not { } amount || amount <= 0m) throw new ValidationException("Enter the amount to forgive on each loan, more than $0.00.");
            if (decimal.Round(amount, 2) != amount) throw new ValidationException("The amount can have at most 2 decimal places.");
            percent = null;
        }
        else
        {
            if (percent is not { } p || p <= 0m || p > 100m) throw new ValidationException("Enter the percentage to forgive: more than 0 and at most 100.");
            if (decimal.Round(p, 6) != p) throw new ValidationException("The percentage can have at most 6 decimal places.");
            amountPerLoan = null;
        }

        if (await ProgramCodeProblemAsync(filter.LoanTypeCode, ct) is { } codeProblem) throw new ValidationException(codeProblem);

        var found = await query.GetAsync(filter, ct); // checks the person may use the query
        var inOtherBatches = await LoansInSubmittedBatchesAsync(found.Rows.Select(r => r.LoanId).ToList(), exceptBatch: null, ct);
        var lines = found.Rows.Select(r =>
        {
            var plan = Plan(method, amountPerLoan, percent, r.OriginalPrincipalAmount, r.CurrentBalance, r.LoanStatus);
            if (plan.SkipReason is null && inOtherBatches.TryGetValue(r.LoanId, out var other)) plan = new(0m, $"The loan is already in submitted batch {other}", null);
            return new ForgivenessBatchLoan
            {
                LoanId = r.LoanId, BalanceAtSave = r.CurrentBalance, PlannedAmount = plan.Amount, SkipReason = plan.SkipReason, Note = plan.Note,
                Status = plan.SkipReason is null ? ForgivenessBatchLoanStatuses.Pending : ForgivenessBatchLoanStatuses.Skipped,
            };
        }).ToList();
        var pending = lines.Where(l => l.Status == ForgivenessBatchLoanStatuses.Pending).ToList();
        if (pending.Count == 0)
            throw new ValidationException(lines.Count == 0 ? "No loans match the filter, so there is nothing to save."
                : $"None of the {lines.Count} loans can be forgiven with this {(method == ForgivenessMethods.Fixed ? "amount" : "percentage")}. Why: {SkipSummary(lines)}.");

        var batch = new ForgivenessBatch
        {
            LoanTypeCode = filter.LoanTypeCode, Method = method, Percent = percent, AmountPerLoan = amountPerLoan, FilterText = DescribeFilter(filter),
            Status = ForgivenessBatchStatuses.Saved, LoanCount = pending.Count, TotalAmount = pending.Sum(l => l.PlannedAmount), Reason = string.IsNullOrEmpty(text) ? null : text,
            Loans = lines,
        };
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        db.ForgivenessBatches.Add(batch);
        using (allowances.Allow(new FieldKey(nameof(ForgivenessBatchLoan), FieldCatalog.CreateField))) await EntityEditing.SaveAsync(db, ct);
        return batch.ForgivenessBatchId;
    }

    /// <summary>The reasons loans were left out, most common first, for example "The loan is paid off or closed (2); The loan is already in submitted batch 4 (1)".</summary>
    private static string SkipSummary(IEnumerable<ForgivenessBatchLoan> lines) =>
        string.Join("; ", lines.Where(l => l.SkipReason is not null).GroupBy(l => l.SkipReason!).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} ({g.Count()})"));

    // ---- looking at batches ----

    public async Task<List<ForgivenessBatchSummary>> ListAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batches = await db.ForgivenessBatches.AsNoTracking().Include(b => b.Program).OrderByDescending(b => b.ForgivenessBatchId).Take(200).ToListAsync(ct);
        var skipped = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.Status == ForgivenessBatchLoanStatuses.Skipped)
            .GroupBy(l => l.ForgivenessBatchId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var names = await NamesAsync(db, batches, ct);
        return batches.Select(b => Summarize(b, skipped.GetValueOrDefault(b.ForgivenessBatchId), names)).ToList();
    }

    public async Task<ForgivenessBatchDetail?> GetAsync(int batchId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batch = await db.ForgivenessBatches.AsNoTracking().Include(b => b.Program).SingleOrDefaultAsync(b => b.ForgivenessBatchId == batchId, ct);
        if (batch is null) return null;
        var rows = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchId == batchId).OrderBy(l => l.Loan.LoanNumber)
            .Select(l => new
            {
                l.ForgivenessBatchLoanId, l.LoanId, l.Loan.LoanNumber, l.Loan.OriginalPrincipalAmount, l.BalanceAtSave, l.PlannedAmount, l.Status, l.SkipReason, l.Note, l.PaymentId, l.RowVersion,
                Borrower = l.Loan.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => new { p.Person.FirstName, p.Person.LastName, p.Person.AccountNumber }).FirstOrDefault(),
            }).ToListAsync(ct);
        var lines = rows.Select(r => new ForgivenessBatchLine(r.ForgivenessBatchLoanId, r.LoanId, r.LoanNumber, r.Borrower is null ? null : $"{r.Borrower.FirstName} {r.Borrower.LastName}",
            r.Borrower?.AccountNumber, r.OriginalPrincipalAmount, r.BalanceAtSave, r.PlannedAmount, r.Status, r.SkipReason, r.Note, r.PaymentId, r.RowVersion)).ToList();
        var names = await NamesAsync(db, [batch], ct);
        var summary = Summarize(batch, lines.Count(l => l.Status == ForgivenessBatchLoanStatuses.Skipped), names);
        var canReverse = set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedAtUtc)) && lines.Any(l => l.Status == ForgivenessBatchLoanStatuses.Posted);
        return new ForgivenessBatchDetail(summary, lines, batch.Status == ForgivenessBatchStatuses.Saved && set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status)), canReverse);
    }

    // ---- submitting and discarding ----

    private static readonly FieldKey[] BatchCompanions =
    [
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.SubmittedByUserId)), new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.SubmittedAtUtc)),
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.DiscardedByUserId)), new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.DiscardedAtUtc)),
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.LoanCount)), new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.TotalAmount)),
        new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.Status)), new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.PlannedAmount)),
        new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.SkipReason)), new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.Note)),
        new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.BalanceAtSave)),
    ];

    /// <summary>
    /// Submits a saved batch: the nightly job will post exactly its list. Each loan is checked again first (a loan paid off since, or one whose balance no longer fits, or one already
    /// in another submitted batch, is skipped with the reason), and the totals are worked out again. Needs Forgiveness Batch › Status = U. Logged: who and when are on the batch.
    /// </summary>
    public async Task<ForgivenessBatchSummary> SubmitAsync(int batchId, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status))) throw new FieldPermissionException(["submit forgiveness batches (Forgiveness Batch › Status)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batch = await db.ForgivenessBatches.Include(b => b.Loans).Include(b => b.Program).SingleOrDefaultAsync(b => b.ForgivenessBatchId == batchId, ct)
            ?? throw new ValidationException("This batch isn't on file.");
        db.Entry(batch).Property(b => b.RowVersion).OriginalValue = rowVersion;
        if (batch.Status != ForgivenessBatchStatuses.Saved) throw new ValidationException($"This batch is {batch.Status.ToLowerInvariant()}, so it can't be submitted.");
        if (batch.Program.ForgivenessMethod != batch.Method)
            throw new ValidationException("The program's forgiveness method has changed since this list was saved. Discard it and make a new one.");

        var ids = batch.Loans.Where(l => l.Status == ForgivenessBatchLoanStatuses.Pending).Select(l => l.LoanId).ToList();
        var inOtherBatches = await LoansInSubmittedBatchesAsync(ids, batchId, ct);
        var current = await CurrentAsync(db, ids, ct);
        foreach (var line in batch.Loans.Where(l => l.Status == ForgivenessBatchLoanStatuses.Pending))
        {
            var now = current[line.LoanId];
            var plan = Plan(batch.Method, batch.AmountPerLoan, batch.Percent, now.Original, now.CurrentBalance, now.LoanStatus);
            if (plan.SkipReason is null && inOtherBatches.TryGetValue(line.LoanId, out var other)) plan = new(0m, $"The loan is already in submitted batch {other}", null);
            (line.BalanceAtSave, line.PlannedAmount, line.Note) = (now.CurrentBalance, plan.Amount, plan.Note);
            if (plan.SkipReason is not null) (line.Status, line.SkipReason) = (ForgivenessBatchLoanStatuses.Skipped, "Changed since the list was saved: " + plan.SkipReason.TrimEnd('.'));
        }
        var pending = batch.Loans.Where(l => l.Status == ForgivenessBatchLoanStatuses.Pending).ToList();
        if (pending.Count == 0) throw new ValidationException("No loan on this list can be forgiven any more, so it wasn't submitted. Discard it and make a new one.");

        (batch.LoanCount, batch.TotalAmount) = (pending.Count, pending.Sum(l => l.PlannedAmount));
        (batch.Status, batch.SubmittedByUserId, batch.SubmittedAtUtc) = (ForgivenessBatchStatuses.Submitted, currentUser.UserId, DateTime.UtcNow);
        using (allowances.Allow(BatchCompanions)) await EntityEditing.SaveAsync(db, ct);
        return (await GetAsync(batchId, ct))!.Batch;
    }

    /// <summary>Throws away a saved batch that is not wanted. It is kept (never deleted) with who discarded it and when. A submitted batch can't be discarded.</summary>
    public async Task DiscardAsync(int batchId, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status))) throw new FieldPermissionException(["discard forgiveness batches (Forgiveness Batch › Status)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batch = await db.ForgivenessBatches.SingleOrDefaultAsync(b => b.ForgivenessBatchId == batchId, ct) ?? throw new ValidationException("This batch isn't on file.");
        db.Entry(batch).Property(b => b.RowVersion).OriginalValue = rowVersion;
        if (batch.Status != ForgivenessBatchStatuses.Saved) throw new ValidationException($"This batch is {batch.Status.ToLowerInvariant()}, so it can't be discarded.");
        (batch.Status, batch.DiscardedByUserId, batch.DiscardedAtUtc) = (ForgivenessBatchStatuses.Discarded, currentUser.UserId, DateTime.UtcNow);
        using (allowances.Allow(BatchCompanions)) await EntityEditing.SaveAsync(db, ct);
    }

    // ---- reversing (R-124) ----

    private static readonly FieldKey[] ReversalKeys =
    [
        new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.Status)), new(nameof(ForgivenessBatchLoan), nameof(ForgivenessBatchLoan.Note)),
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status)), new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedByUserId)),
        new(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversalReason)),
    ];

    private async Task RequireReversePermissionAsync(string? reason, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedAtUtc)))
            throw new FieldPermissionException(["reverse a forgiveness (Forgiveness Batch › Reversed At Utc)"]);
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Type why the forgiveness is being reversed.");
        if (reason.Trim().Length > MaxReasonLength) throw new ValidationException($"The reason can be at most {MaxReasonLength} characters.");
    }

    /// <summary>
    /// Reverses the forgiveness on one loan of a posted batch (R-124): the forgiveness payment stays in the history, marked reversed, and the loan's balances go back as if it had not been
    /// posted. The batch's row is marked reversed in the same transaction, and when it was the last one the batch becomes Reversed. Needs Forgiveness Batch › Reversed At Utc = U and a reason.
    /// </summary>
    public async Task ReverseLoanAsync(int batchLoanId, byte[] rowVersion, string reason, bool byMistake, CancellationToken ct = default)
    {
        await RequireReversePermissionAsync(reason, ct);
        var text = reason.Trim();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchLoanId == batchLoanId)
            .Select(l => new { l.ForgivenessBatchLoanId, l.ForgivenessBatchId, l.Status, l.PaymentId, BatchStatus = l.Batch.Status, PaymentRowVersion = l.Payment == null ? null : l.Payment.RowVersion })
            .SingleOrDefaultAsync(ct) ?? throw new ValidationException("This loan isn't on a batch.");
        if (row.Status != ForgivenessBatchLoanStatuses.Posted || row.PaymentId is not { } paymentId || row.PaymentRowVersion is null)
            throw new ValidationException("This loan has not been forgiven by the batch, or its forgiveness is already reversed.");

        using (allowances.Allow(ReversalKeys))
            await payments.ReverseForgivenessAsync(paymentId, row.PaymentRowVersion, byMistake, text, (saveDb, _) =>
            {
                var tracked = saveDb.ForgivenessBatchLoans.Find(batchLoanId)!;
                saveDb.Entry(tracked).Property(l => l.RowVersion).OriginalValue = rowVersion;
                (tracked.Status, tracked.Note) = (ForgivenessBatchLoanStatuses.Reversed, "Reversed: " + (text.Length > 190 ? text[..190] : text));
                var batch = saveDb.ForgivenessBatches.Find(row.ForgivenessBatchId)!;
                batch.ReversalReason ??= text;
                var othersStillForgiven = saveDb.ForgivenessBatchLoans.Count(l => l.ForgivenessBatchId == row.ForgivenessBatchId && l.Status == ForgivenessBatchLoanStatuses.Posted
                    && l.ForgivenessBatchLoanId != batchLoanId);
                if (othersStillForgiven == 0)
                    (batch.Status, batch.ReversedByUserId, batch.ReversedAtUtc) = (ForgivenessBatchStatuses.Reversed, currentUser.UserId, DateTime.UtcNow);
            }, ct);
    }

    /// <summary>
    /// Reverses every loan of a posted batch that is still forgiven, one at a time, each in its own transaction. A loan that can't be reversed (for example someone changed it a moment ago) is
    /// reported and stays forgiven; reverse the batch again to try those. The batch becomes Reversed once none is left.
    /// </summary>
    public async Task<ForgivenessReversalResult> ReverseBatchAsync(int batchId, byte[] rowVersion, string reason, bool byMistake, CancellationToken ct = default)
    {
        await RequireReversePermissionAsync(reason, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batch = await db.ForgivenessBatches.AsNoTracking().SingleOrDefaultAsync(b => b.ForgivenessBatchId == batchId, ct) ?? throw new ValidationException("This batch isn't on file.");
        if (!batch.RowVersion.SequenceEqual(rowVersion)) throw new ValidationException(ValidationException.ChangedByOthers);
        if (batch.Status != ForgivenessBatchStatuses.Posted) throw new ValidationException($"This batch is {batch.Status.ToLowerInvariant()}. Only a posted batch can be reversed.");

        var rows = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchId == batchId && l.Status == ForgivenessBatchLoanStatuses.Posted)
            .OrderBy(l => l.ForgivenessBatchLoanId).Select(l => new { l.ForgivenessBatchLoanId, l.Loan.LoanNumber }).ToListAsync(ct);
        var done = 0;
        var problems = new List<string>();
        foreach (var row in rows)
        {
            try
            {
                var version = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchLoanId == row.ForgivenessBatchLoanId).Select(l => l.RowVersion).SingleAsync(ct);
                await ReverseLoanAsync(row.ForgivenessBatchLoanId, version, reason, byMistake, ct);
                done++;
            }
            catch (ValidationException ex)
            {
                problems.Add($"Loan {row.LoanNumber}: {ex.Message}");
            }
        }
        var status = await db.ForgivenessBatches.AsNoTracking().Where(b => b.ForgivenessBatchId == batchId).Select(b => b.Status).SingleAsync(ct);
        return new ForgivenessReversalResult(done, problems, status == ForgivenessBatchStatuses.Reversed);
    }

    // ---- helpers ----

    internal sealed record LoanNow(string LoanStatus, decimal Original, decimal CurrentBalance);

    internal static async Task<Dictionary<int, LoanNow>> CurrentAsync(SlsDbContext db, List<int> loanIds, CancellationToken ct)
    {
        var rows = await db.Loans.AsNoTracking().Where(l => loanIds.Contains(l.LoanId)).Select(l => new
        {
            l.LoanId, l.LoanStatus, l.OriginalPrincipalAmount, l.PrincipalBalance, l.InterestAccrued,
            Fees = l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived
                + l.ReturnedFeeAssessed - l.ReturnedFeePaid - l.ReturnedFeeWaived + l.SkipTraceFeeAssessed - l.SkipTraceFeePaid - l.SkipTraceFeeWaived,
        }).ToListAsync(ct);
        return rows.ToDictionary(r => r.LoanId, r => new LoanNow(r.LoanStatus, r.OriginalPrincipalAmount, ForgivenessQueryService.CurrentBalanceOf(r.PrincipalBalance, r.InterestAccrued, r.Fees).Total));
    }

    /// <summary>For each loan that is on a submitted or posting batch (other than <paramref name="exceptBatch"/>), that batch's number.</summary>
    private async Task<Dictionary<int, int>> LoansInSubmittedBatchesAsync(List<int> loanIds, int? exceptBatch, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var open = new[] { ForgivenessBatchStatuses.Submitted, ForgivenessBatchStatuses.Posting };
        var found = new Dictionary<int, int>();
        foreach (var chunk in loanIds.Chunk(1000))
        {
            var rows = await db.ForgivenessBatchLoans.AsNoTracking()
                .Where(l => chunk.Contains(l.LoanId) && l.Status == ForgivenessBatchLoanStatuses.Pending && open.Contains(l.Batch.Status) && l.ForgivenessBatchId != exceptBatch)
                .Select(l => new { l.LoanId, l.ForgivenessBatchId }).ToListAsync(ct);
            foreach (var r in rows) found.TryAdd(r.LoanId, r.ForgivenessBatchId);
        }
        return found;
    }

    private async Task<Dictionary<int, string>> NamesAsync(SlsDbContext db, List<ForgivenessBatch> batches, CancellationToken ct)
    {
        var ids = batches.SelectMany(b => new int?[] { b.CreatedByUserId, b.SubmittedByUserId, b.ReversedByUserId }).Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.AppUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
    }

    private ForgivenessBatchSummary Summarize(ForgivenessBatch b, int skipped, Dictionary<int, string> names) => new(
        b.ForgivenessBatchId, b.RowVersion, b.LoanTypeCode, b.Program.LoanProgramName, b.Method, b.Percent, b.AmountPerLoan, b.Status, b.LoanCount, skipped, b.TotalAmount, b.Reason,
        b.FilterText, names.GetValueOrDefault(b.CreatedByUserId) ?? "", business.ToBusinessTime(b.CreatedAtUtc),
        b.SubmittedByUserId is { } by ? names.GetValueOrDefault(by) ?? "" : null, b.SubmittedAtUtc is { } at ? business.ToBusinessTime(at) : null,
        b.PostedAtUtc is { } posted ? business.ToBusinessTime(posted) : null,
        b.ReversedByUserId is { } rby ? names.GetValueOrDefault(rby) ?? "" : null, b.ReversedAtUtc is { } rat ? business.ToBusinessTime(rat) : null, b.ReversalReason);

    /// <summary>The filter in words, for the batch's log.</summary>
    public static string DescribeFilter(ForgivenessQueryFilter f)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(f.LoanTypeCode)) parts.Add($"loan type {f.LoanTypeCode}");
        if (!string.IsNullOrEmpty(f.LoanStatus)) parts.Add($"status {f.LoanStatus}");
        if (f.RateFrom is not null || f.RateTo is not null) parts.Add($"interest rate {Range(f.RateFrom, f.RateTo, "0.######")}%");
        if (f.BalanceFrom is not null || f.BalanceTo is not null) parts.Add($"current balance {Range(f.BalanceFrom, f.BalanceTo, "0.00")}");
        if (f.PeriodFrom is not null || f.PeriodTo is not null)
            parts.Add("academic period " + (f.PeriodFrom is not null && f.PeriodTo is not null ? $"{AcademicPeriods.Text(f.PeriodFrom)} to {AcademicPeriods.Text(f.PeriodTo)}"
                : f.PeriodFrom is not null ? $"from {AcademicPeriods.Text(f.PeriodFrom)}" : $"up to {AcademicPeriods.Text(f.PeriodTo)}"));
        return parts.Count == 0 ? "all loans" : string.Join("; ", parts);

        static string Range(decimal? from, decimal? to, string format) =>
            from is not null && to is not null ? $"{from.Value.ToString(format, CultureInfo.InvariantCulture)} to {to.Value.ToString(format, CultureInfo.InvariantCulture)}"
            : from is not null ? $"from {from.Value.ToString(format, CultureInfo.InvariantCulture)}" : $"up to {to!.Value.ToString(format, CultureInfo.InvariantCulture)}";
    }

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view forgiveness batches"]);
    }
}
