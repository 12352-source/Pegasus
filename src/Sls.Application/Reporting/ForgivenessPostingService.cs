using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <summary>What one run did for one batch.</summary>
/// <param name="Problem">Set when the batch could not be worked on at all (for example its program has no forgiveness payment code).</param>
public sealed record ForgivenessPostingBatch(int ForgivenessBatchId, int Posted, int Skipped, int Failed, decimal Amount, bool Finished, string? Problem);

public sealed record ForgivenessPostingSummary(IReadOnlyList<ForgivenessPostingBatch> Batches)
{
    /// <summary>A person needs to look: a batch with a problem, or a loan that couldn't be posted.</summary>
    public bool NeedsAttention => Batches.Any(b => b.Problem is not null || b.Failed > 0);
}

/// <summary>
/// The nightly forgiveness run (R-123, docs/02 "Forgiveness methods, the query, batches and reversal"): posts exactly the saved list of every submitted batch, one forgiveness
/// payment per loan, using the program's forgiveness payment code. Each loan is checked again first and skipped, with the reason, if it no longer qualifies. A loan's payment and
/// its row on the list are saved in one transaction, so a rerun, or a crash part-way, never forgives a loan twice. Runs as SYSTEM.
/// </summary>
public class ForgivenessPostingService(IDbContextFactory<SlsDbContext> dbFactory, PaymentService payments, BusinessClock business)
{
    /// <param name="dryRun">Works out what would happen and changes nothing.</param>
    /// <param name="asOf">The day the forgiveness takes effect: today, unless a test says otherwise.</param>
    public async Task<ForgivenessPostingSummary> RunAsync(bool dryRun, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var today = asOf ?? business.Today;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var open = new[] { ForgivenessBatchStatuses.Submitted, ForgivenessBatchStatuses.Posting };
        var batchIds = await db.ForgivenessBatches.AsNoTracking().Where(b => open.Contains(b.Status)).OrderBy(b => b.ForgivenessBatchId).Select(b => b.ForgivenessBatchId).ToListAsync(ct);
        var results = new List<ForgivenessPostingBatch>();
        foreach (var id in batchIds) results.Add(await RunBatchAsync(id, today, dryRun, ct));
        return new ForgivenessPostingSummary(results);
    }

    private async Task<ForgivenessPostingBatch> RunBatchAsync(int batchId, DateOnly today, bool dryRun, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var batch = await db.ForgivenessBatches.Include(b => b.Program).SingleAsync(b => b.ForgivenessBatchId == batchId, ct);
        var code = batch.Program.ForgivenessPaymentCode;
        var codeOk = code is not null && await db.PaymentApplicationCodes.AsNoTracking().AnyAsync(c => c.ApplicationCode == code && c.IsForgiveness && c.IsActive, ct);
        if (!codeOk)
            return new(batchId, 0, 0, 0, 0m, false, $"Program {batch.LoanTypeCode} has no active forgiveness payment code, so nothing was posted. Choose one on the Loan Programs page.");
        if (batch.Program.ForgivenessMethod != batch.Method)
            return new(batchId, 0, 0, 0, 0m, false, $"Program {batch.LoanTypeCode}'s forgiveness method has changed since the batch was submitted, so nothing was posted.");

        if (!dryRun && batch.Status == ForgivenessBatchStatuses.Submitted)
        {
            batch.Status = ForgivenessBatchStatuses.Posting;
            await db.SaveChangesAsync(ct);
        }

        var pending = await db.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchId == batchId && l.Status == ForgivenessBatchLoanStatuses.Pending)
            .OrderBy(l => l.ForgivenessBatchLoanId).Select(l => new { l.ForgivenessBatchLoanId, l.LoanId, l.RowVersion }).ToListAsync(ct);
        var current = await ForgivenessBatchService.CurrentAsync(db, pending.Select(l => l.LoanId).ToList(), ct);
        int posted = 0, skipped = 0, failed = 0;
        var total = 0m;

        foreach (var row in pending)
        {
            var now = current[row.LoanId];
            var plan = ForgivenessBatchService.Plan(batch.Method, batch.AmountPerLoan, batch.Percent, now.Original, now.CurrentBalance, now.LoanStatus);
            if (plan.SkipReason is not null)
            {
                skipped++;
                if (!dryRun) await MarkSkippedAsync(row.ForgivenessBatchLoanId, row.RowVersion, "Changed since the batch was submitted: " + plan.SkipReason.TrimEnd('.'), ct);
                continue;
            }
            if (dryRun) { posted++; total += plan.Amount; continue; }

            try
            {
                var loanVersion = await db.Loans.AsNoTracking().Where(l => l.LoanId == row.LoanId).Select(l => l.RowVersion).SingleAsync(ct);
                // The payment and this row are saved together: the row then points at the payment, so the loan can't be forgiven twice.
                await payments.PostAsync(row.LoanId, loanVersion, plan.Amount, today, PaymentSources.Other, code, (saveDb, payment) =>
                {
                    var tracked = saveDb.ForgivenessBatchLoans.Find(row.ForgivenessBatchLoanId)!;
                    saveDb.Entry(tracked).Property(l => l.RowVersion).OriginalValue = row.RowVersion;
                    (tracked.Status, tracked.PlannedAmount, tracked.BalanceAtSave, tracked.Note, tracked.Payment) =
                        (ForgivenessBatchLoanStatuses.Posted, plan.Amount, now.CurrentBalance, plan.Note, payment);
                }, ct);
                posted++;
                total += plan.Amount;
            }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException)
            {
                failed++; // stays pending: the next run tries it again, and the note says why it didn't go
                await NoteAsync(row.ForgivenessBatchLoanId, "Could not be posted: " + Truncate(ex.Message), ct);
            }
        }

        var finished = false;
        if (!dryRun && failed == 0)
        {
            await using var done = await dbFactory.CreateDbContextAsync(ct);
            var postedRows = await done.ForgivenessBatchLoans.AsNoTracking().Where(l => l.ForgivenessBatchId == batchId && l.Status == ForgivenessBatchLoanStatuses.Posted).Select(l => l.PlannedAmount).ToListAsync(ct);
            var stillPending = await done.ForgivenessBatchLoans.AsNoTracking().AnyAsync(l => l.ForgivenessBatchId == batchId && l.Status == ForgivenessBatchLoanStatuses.Pending, ct);
            if (!stillPending)
            {
                var finishing = await done.ForgivenessBatches.SingleAsync(b => b.ForgivenessBatchId == batchId, ct);
                (finishing.Status, finishing.PostedAtUtc, finishing.LoanCount, finishing.TotalAmount) = (ForgivenessBatchStatuses.Posted, DateTime.UtcNow, postedRows.Count, postedRows.Sum());
                await done.SaveChangesAsync(ct);
                finished = true;
            }
        }
        return new(batchId, posted, skipped, failed, total, finished, null);
    }

    private async Task MarkSkippedAsync(int rowId, byte[] rowVersion, string reason, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ForgivenessBatchLoans.SingleAsync(l => l.ForgivenessBatchLoanId == rowId, ct);
        db.Entry(row).Property(l => l.RowVersion).OriginalValue = rowVersion;
        (row.Status, row.SkipReason, row.PlannedAmount) = (ForgivenessBatchLoanStatuses.Skipped, Truncate(reason), 0m);
        await db.SaveChangesAsync(ct);
    }

    private async Task NoteAsync(int rowId, string note, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ForgivenessBatchLoans.SingleAsync(l => l.ForgivenessBatchLoanId == rowId, ct);
        row.Note = Truncate(note);
        await db.SaveChangesAsync(ct);
    }

    private static string Truncate(string text) => text.Length <= 200 ? text : text[..197] + "...";
}
