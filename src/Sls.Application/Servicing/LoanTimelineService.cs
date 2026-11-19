using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <summary>One row of a loan's Timeline tab.</summary>
public sealed record TimelineLine(long LoanEventId, DateOnly EventDate, string EventType, string Label, string Summary, string? Details, string WrittenBy, DateTime WrittenAtUtc);

/// <summary>
/// Reads a loan's Timeline (R-83 – R-85, Q-136): whoever can see the loan can see it (no separate permission), staff only.
/// </summary>
public class LoanTimelineService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public const int MaxLines = 1000;

    /// <summary>The loan's events, newest first (the latest <see cref="MaxLines"/>).</summary>
    public async Task<List<TimelineLine>> GetAsync(int loanId, CancellationToken ct = default)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).CanViewPage("Loans")) throw new FieldPermissionException(["see a loan's timeline"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var events = await db.LoanEvents.AsNoTracking().Where(e => e.LoanId == loanId)
            .OrderByDescending(e => e.EventDate).ThenByDescending(e => e.LoanEventId).Take(MaxLines).ToListAsync(ct);
        var userIds = events.Select(e => e.CreatedByUserId).Distinct().ToList();
        var names = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        return [.. events.Select(e => new TimelineLine(e.LoanEventId, e.EventDate, e.EventType, LoanEventTypes.Label(e.EventType), e.Summary, e.Details,
            names.GetValueOrDefault(e.CreatedByUserId) ?? "", e.CreatedAtUtc))];
    }
}

/// <summary>What a backfill did (or, in a dry run, would do).</summary>
public sealed record TimelineBackfillSummary(bool DryRun, int Loans, int Events);

/// <summary>
/// Builds the earlier events of loans that were loaded before the Timeline existed, once, from what the system already holds (Q-136 b): the loan and
/// its terms, deferments, late fees and waivers, disclosures, and the change history (status, ACH, first delinquency). Best effort: a loan that already has any
/// event is left alone, so running it again changes nothing. Each built event says so in its details.
/// </summary>
public class LoanTimelineBackfill(IDbContextFactory<SlsDbContext> dbFactory)
{
    private const int Batch = 200;
    private const string BuiltNote = "(Built later from the change history; it was not recorded at the time.)";

    public async Task<TimelineBackfillSummary> RunAsync(bool dryRun, CancellationToken ct = default)
    {
        int loans = 0, events = 0, after = 0;
        while (true)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var ids = await db.Loans.AsNoTracking().Where(l => l.LoanId > after && !db.LoanEvents.Any(e => e.LoanId == l.LoanId))
                .OrderBy(l => l.LoanId).Select(l => l.LoanId).Take(Batch).ToListAsync(ct);
            if (ids.Count == 0) break;
            after = ids[^1];
            var built = await BuildAsync(db, ids, ct);
            loans += ids.Count;
            events += built.Count;
            if (dryRun) continue;
            db.LoanEvents.AddRange(built.OrderBy(b => b.LoanId).ThenBy(b => b.EventDate));
            await db.SaveChangesAsync(ct);
        }
        return new TimelineBackfillSummary(dryRun, loans, events);
    }

    private static DateOnly Day(DateTime utc) => DateOnly.FromDateTime(utc);

    private static async Task<List<LoanEvent>> BuildAsync(SlsDbContext db, List<int> ids, CancellationToken ct)
    {
        var result = new List<LoanEvent>();
        void Add(int loanId, DateOnly date, string type, string summary, string? details = null, int? termId = null, int? defermentId = null) =>
            result.Add(new LoanEvent
            {
                LoanId = loanId, EventDate = date, EventType = type, Summary = summary.Length <= LoanTimeline.MaxSummaryLength ? summary : summary[..(LoanTimeline.MaxSummaryLength - 1)] + "…",
                Details = string.IsNullOrEmpty(details) ? BuiltNote : details + "\n" + BuiltNote, PaymentTermId = termId, LoanDefermentId = defermentId,
            });

        var loans = await db.Loans.AsNoTracking().Where(l => ids.Contains(l.LoanId)).ToListAsync(ct);
        foreach (var loan in loans)
            Add(loan.LoanId, Day(loan.CreatedAtUtc), LoanEventTypes.Loaded, $"Loaded into {loan.LoanTypeCode}: original principal {LoanTimeline.Money(loan.OriginalPrincipalAmount)}",
                $"Opened: {loan.LoanOpenDate:yyyy-MM-dd}\nInterest starts: {loan.InterestStartDate:yyyy-MM-dd}");

        var terms = await db.PaymentTerms.AsNoTracking().Where(t => ids.Contains(t.LoanId)).OrderBy(t => t.PaymentTermId).ToListAsync(ct);
        foreach (var group in terms.GroupBy(t => t.LoanId))
        {
            var first = true;
            foreach (var t in group)
            {
                Add(t.LoanId, Day(t.CreatedAtUtc), first ? LoanEventTypes.TermsGenerated : LoanEventTypes.TermsChanged,
                    (first ? "Repayment terms generated: " : "Terms changed: ") + LoanTimeline.TermSummary(t), LoanTimeline.TermDetails(t), t.PaymentTermId);
                first = false;
            }
        }

        foreach (var d in await db.LoanDeferments.AsNoTracking().Where(d => ids.Contains(d.LoanId)).ToListAsync(ct))
        {
            Add(d.LoanId, d.StartDate, LoanEventTypes.DefermentBegan,
                $"Deferment began ({d.DefermentTypeCode}): {d.StartDate:yyyy-MM-dd} to {d.ExpectedEndDate:yyyy-MM-dd}", d.Note, defermentId: d.LoanDefermentId);
            if (d.Status == DefermentStatuses.Ended)
                Add(d.LoanId, d.EndDate ?? d.ExpectedEndDate, LoanEventTypes.DefermentEnded, $"Deferment ended; repayment started {DefermentRules.RepaymentStarts(d.EndDate ?? d.ExpectedEndDate):yyyy-MM-dd}", defermentId: d.LoanDefermentId);
            else if (d.Status == DefermentStatuses.Cancelled)
                Add(d.LoanId, Day(d.UpdatedAtUtc), LoanEventTypes.DefermentEnded, "Deferment undone", d.Note, defermentId: d.LoanDefermentId);
        }

        foreach (var f in await db.LoanLateFees.AsNoTracking().Where(f => ids.Contains(f.LoanId) && f.FeeAmount != 0m).ToListAsync(ct))
            Add(f.LoanId, f.AssessedDate, LoanEventTypes.FeeCharged,
                $"Late fee charged: {LoanTimeline.Money(f.FeeAmount)} for the {f.InstallmentDueDate:yyyy-MM-dd} installment ({f.DaysLateWhenAssessed} days late)");
        foreach (var w in await db.LoanLateFeeWaivers.AsNoTracking().Where(w => ids.Contains(w.LateFee.LoanId)).Select(w => new { w.LateFee.LoanId, w.Amount, w.WaivedDate, w.Reason, w.IsReversed, w.ReversedDate, w.ReversalReason }).ToListAsync(ct))
        {
            Add(w.LoanId, w.WaivedDate, LoanEventTypes.FeeWaived, $"Late fee waived: {LoanTimeline.Money(w.Amount)}", w.Reason);
            if (w.IsReversed) Add(w.LoanId, w.ReversedDate ?? w.WaivedDate, LoanEventTypes.FeeCharged, $"Late fee waiver undone: {LoanTimeline.Money(w.Amount)} is owed again", w.ReversalReason);
        }

        foreach (var row in await db.RepaymentDisclosureLoans.AsNoTracking().Where(r => ids.Contains(r.LoanId))
                     .Select(r => new { r.LoanId, r.RepaymentDisclosure.CreatedAtUtc }).ToListAsync(ct))
            Add(row.LoanId, Day(row.CreatedAtUtc), LoanEventTypes.DisclosureSent, "Repayment disclosure sent");

        // The change history: status, ACH and delinquency (a deferred status is covered by the deferment events).
        var keys = ids.Select(i => i.ToString()).ToList();
        var history = await db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == "Loans" && keys.Contains(a.RecordKey) && a.Action == AuditActions.Update
                && (a.FieldName == nameof(Loan.LoanStatus) || a.FieldName == nameof(Loan.PaymentMethod) || a.FieldName == nameof(Loan.DateOfFirstDelinquency) || a.FieldName == nameof(Loan.DaysPastDue)))
            .OrderBy(a => a.AuditLogId).ToListAsync(ct);
        foreach (var a in history)
        {
            var loanId = int.Parse(a.RecordKey);
            var date = Day(a.OccurredAtUtc);
            switch (a.FieldName)
            {
                case nameof(Loan.LoanStatus) when a.OldValue != LoanStatuses.Deferred && a.NewValue != LoanStatuses.Deferred:
                    Add(loanId, date, LoanEventTypes.StatusChanged, $"Status changed from {a.OldValue} to {a.NewValue}");
                    break;
                case nameof(Loan.PaymentMethod) when a.NewValue == PaymentMethods.Ach:
                    Add(loanId, date, LoanEventTypes.AchBegan, "Put on ACH");
                    break;
                case nameof(Loan.PaymentMethod) when a.OldValue == PaymentMethods.Ach:
                    Add(loanId, date, LoanEventTypes.AchEnded, "Left ACH");
                    break;
                case nameof(Loan.DateOfFirstDelinquency) when string.IsNullOrEmpty(a.OldValue) && !string.IsNullOrEmpty(a.NewValue):
                    Add(loanId, date, LoanEventTypes.FirstDelinquent, "First delinquent");
                    break;
                case nameof(Loan.DaysPastDue) when int.TryParse(a.OldValue, out var before) && before > 0 && a.NewValue == "0":
                    Add(loanId, date, LoanEventTypes.CaughtUp, "Caught up: nothing was past due");
                    break;
            }
        }
        return result;
    }
}
