using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.JobRuns;

/// <summary>What to look for on the Job Runs page (R-129). Dates are business days. Quiet runs (nothing to do) are listed only when asked for.</summary>
public sealed record JobRunFilter(string? Job = null, string? Severity = null, DateOnly? From = null, DateOnly? To = null, bool UnreviewedOnly = false, bool IncludeQuiet = false);

public sealed record JobRunRow(
    int JobRunId, byte[] RowVersion, string JobName, string Target, DateTime Started, DateTime Ended, int ExitCode, string Severity, bool IsQuiet, string Summary,
    DateTime? ReviewedAt, string? ReviewedBy, string? ReviewNote)
{
    /// <summary>A Warning or Error nobody has looked at yet.</summary>
    public bool NeedsReview => Severity != JobRunSeverities.Ok && ReviewedAt is null;
}

public sealed record JobRunDetail(JobRunRow Run, string? Output, string? HookOutput, string? SiteId, string MachineName, bool CanReview);

/// <summary>A job that has run before but not when expected (R-131).</summary>
public sealed record LateJob(string JobName, DateTime LastRun, TimeSpan Expected);

/// <summary>
/// What the status light shows (R-130): <see cref="Severity"/> is Error if any run is an unreviewed Error, else Warning if any run is an unreviewed Warning or a job is late, else OK.
/// </summary>
public sealed record JobStatus(string Severity, int UnreviewedErrors, int UnreviewedWarnings, IReadOnlyList<LateJob> Late, bool HeartbeatStopped = false)
{
    /// <summary>One line for the light's tooltip and the Job Runs page.</summary>
    public string Text
    {
        get
        {
            if (Severity == JobRunSeverities.Ok) return "All scheduled jobs ran cleanly.";
            var parts = new List<string>();
            if (UnreviewedErrors > 0) parts.Add($"{UnreviewedErrors} run{(UnreviewedErrors == 1 ? "" : "s")} with an error");
            if (UnreviewedWarnings > 0) parts.Add($"{UnreviewedWarnings} with a warning");
            if (HeartbeatStopped) parts.Add("the job scheduler has stopped, so no job will start");
            if (Late.Count > 0) parts.Add($"late: {string.Join(", ", Late.Select(l => l.JobName))}");
            return string.Join("; ", parts) + ".";
        }
    }
}

/// <summary>
/// The Job Runs page and the status light (R-126 – R-131, docs/02 "JobRun and the status light"). The runs are written by deploy\run-job.ps1; this reads them, and lets a person with
/// Job Run › Reviewed At Utc = U mark a Warning or an Error reviewed, with a note. Needs any Job Run field at I to see anything.
/// </summary>
public class JobRunService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser, BusinessClock business, NexusScheduler nexus)
{
    public const int MaxRows = 300, MaxNoteLength = 500;

    public static bool CanView(PermissionSet p) => p.CanViewPage(FieldCatalog.JobRunsPage);

    public async Task<bool> CanViewAsync(CancellationToken ct = default) => CanView(await permissions.GetForCurrentUserAsync(ct));

    /// <summary>Whether this person may mark runs reviewed: Job Run › Reviewed At Utc = U.</summary>
    public async Task<bool> CanReviewAsync(CancellationToken ct = default) => (await permissions.GetForCurrentUserAsync(ct)).CanUpdate(nameof(JobRun), nameof(JobRun.ReviewedAtUtc));

    private async Task<PermissionSet> RequireViewAsync(CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!CanView(set)) throw new FieldPermissionException(["view job runs"]);
        return set;
    }

    private DateTime? StartUtc(DateOnly? day) => day is { } d ? business.ToUtc(d.ToDateTime(TimeOnly.MinValue)) : null;

    private IQueryable<JobRun> Where(IQueryable<JobRun> query, JobRunFilter f)
    {
        if (!f.IncludeQuiet) query = query.Where(r => !r.IsQuiet);
        if (!string.IsNullOrEmpty(f.Job)) query = query.Where(r => r.JobName == f.Job);
        if (!string.IsNullOrEmpty(f.Severity)) query = query.Where(r => r.Severity == f.Severity);
        if (f.UnreviewedOnly) query = query.Where(r => r.Severity != JobRunSeverities.Ok && r.ReviewedAtUtc == null);
        if (StartUtc(f.From) is { } from) query = query.Where(r => r.StartedAtUtc >= from);
        if (StartUtc(f.To?.AddDays(1)) is { } before) query = query.Where(r => r.StartedAtUtc < before);
        return query;
    }

    private JobRunRow Row(JobRun r, Dictionary<int, string> names) => new(r.JobRunId, r.RowVersion, r.JobName, r.Target, business.ToBusinessTime(r.StartedAtUtc), business.ToBusinessTime(r.EndedAtUtc),
        r.ExitCode, r.Severity, r.IsQuiet, r.Summary, r.ReviewedAtUtc is { } at ? business.ToBusinessTime(at) : null,
        r.ReviewedByUserId is { } by ? names.GetValueOrDefault(by) ?? "" : null, r.ReviewNote);

    private static async Task<Dictionary<int, string>> NamesAsync(SlsDbContext db, IEnumerable<JobRun> runs, CancellationToken ct)
    {
        var ids = runs.Where(r => r.ReviewedByUserId is not null).Select(r => r.ReviewedByUserId!.Value).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.AppUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
    }

    /// <summary>The newest runs that match, newest first (at most <see cref="MaxRows"/>), and how many matched in all.</summary>
    public async Task<(List<JobRunRow> Rows, int Total)> ListAsync(JobRunFilter filter, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = Where(db.JobRuns.AsNoTracking(), filter);
        var total = await query.CountAsync(ct);
        var runs = await query.OrderByDescending(r => r.StartedAtUtc).ThenByDescending(r => r.JobRunId).Take(MaxRows)
            .Select(r => new JobRun
            {
                JobRunId = r.JobRunId, RowVersion = r.RowVersion, JobName = r.JobName, Target = r.Target, StartedAtUtc = r.StartedAtUtc, EndedAtUtc = r.EndedAtUtc, ExitCode = r.ExitCode,
                Severity = r.Severity, IsQuiet = r.IsQuiet, Summary = r.Summary, ReviewedAtUtc = r.ReviewedAtUtc, ReviewedByUserId = r.ReviewedByUserId, ReviewNote = r.ReviewNote,
            }).ToListAsync(ct); // the big output columns are not read for the list
        var names = await NamesAsync(db, runs, ct);
        return (runs.Select(r => Row(r, names)).ToList(), total);
    }

    public async Task<JobRunDetail?> GetAsync(int jobRunId, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.JobRuns.AsNoTracking().SingleOrDefaultAsync(r => r.JobRunId == jobRunId, ct);
        if (run is null) return null;
        var names = await NamesAsync(db, [run], ct);
        var row = Row(run, names);
        return new JobRunDetail(row, run.Output, run.HookOutput, run.SiteId, run.MachineName, row.NeedsReview && set.CanUpdate(nameof(JobRun), nameof(JobRun.ReviewedAtUtc)));
    }

    // ---- reviewing ----

    private static readonly FieldKey[] ReviewCompanions =
    [
        new(nameof(JobRun), nameof(JobRun.ReviewedByUserId)), new(nameof(JobRun), nameof(JobRun.ReviewNote)),
    ];

    private async Task<string> RequireReviewAsync(string? note, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(JobRun), nameof(JobRun.ReviewedAtUtc))) throw new FieldPermissionException(["mark job runs reviewed (Job Run › Reviewed At Utc)"]);
        var text = note?.Trim();
        if (string.IsNullOrEmpty(text)) throw new ValidationException("Type a note saying what you found or did.");
        if (text.Length > MaxNoteLength) throw new ValidationException($"The note can be at most {MaxNoteLength} characters.");
        return text;
    }

    /// <summary>Marks one Warning or Error run reviewed (R-129). Needs Job Run › Reviewed At Utc = U and a note.</summary>
    public async Task MarkReviewedAsync(int jobRunId, byte[] rowVersion, string note, CancellationToken ct = default)
    {
        var text = await RequireReviewAsync(note, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.JobRuns.SingleOrDefaultAsync(r => r.JobRunId == jobRunId, ct) ?? throw new ValidationException("This run isn't on file.");
        db.Entry(run).Property(r => r.RowVersion).OriginalValue = rowVersion;
        if (run.Severity == JobRunSeverities.Ok) throw new ValidationException("A run that went fine has nothing to review.");
        if (run.ReviewedAtUtc is not null) throw new ValidationException("This run has already been marked reviewed.");
        (run.ReviewedAtUtc, run.ReviewedByUserId, run.ReviewNote) = (DateTime.UtcNow, currentUser.UserId, text);
        using (allowances.Allow(ReviewCompanions)) await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Marks every unreviewed Warning and Error that matches the filter reviewed with one note, in one save. Returns how many.</summary>
    public async Task<int> MarkAllReviewedAsync(JobRunFilter filter, string note, CancellationToken ct = default)
    {
        var text = await RequireReviewAsync(note, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var runs = await Where(db.JobRuns, filter with { UnreviewedOnly = true }).Take(MaxRows).ToListAsync(ct);
        if (runs.Count == 0) return 0;
        var now = DateTime.UtcNow;
        foreach (var run in runs) (run.ReviewedAtUtc, run.ReviewedByUserId, run.ReviewNote) = (now, currentUser.UserId, text);
        using (allowances.Allow(ReviewCompanions)) await EntityEditing.SaveAsync(db, ct);
        return runs.Count;
    }

    // ---- the status light ----

    /// <summary>The light (R-130): the worst unreviewed run, or a late job (R-131). Needs the same permission as the page.</summary>
    public async Task<JobStatus> StatusAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var unreviewed = await db.JobRuns.AsNoTracking().Where(r => r.Severity != JobRunSeverities.Ok && r.ReviewedAtUtc == null)
            .GroupBy(r => r.Severity).Select(g => new { Severity = g.Key, Count = g.Count() }).ToListAsync(ct);
        var latest = await db.JobRuns.AsNoTracking().GroupBy(r => r.JobName).Select(g => new { Job = g.Key, Last = g.Max(r => r.StartedAtUtc) }).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var late = latest.Where(l => now - l.Last > JobRunRules.MaxGap(l.Job))
            .Select(l => new LateJob(l.Job, business.ToBusinessTime(l.Last), JobRunRules.MaxGap(l.Job))).OrderBy(l => l.JobName).ToList();
        // Internal: the heartbeat has stopped. Nexus: it does not answer (R-151). Either way no job will start.
        bool stopped;
        if (nexus.Enabled) stopped = !(await nexus.HealthAsync(ct)).Ok;
        else
        {
            var lastTick = await db.JobSchedulerStatuses.AsNoTracking().Select(s => s.LastTickAtUtc).FirstOrDefaultAsync(ct);
            stopped = lastTick is { } tick && now - tick > JobScheduleRules.HeartbeatStopped; // only once it has ticked: a computer with no heartbeat has nothing to watch
        }
        return Combine(unreviewed.FirstOrDefault(u => u.Severity == JobRunSeverities.Error)?.Count ?? 0, unreviewed.FirstOrDefault(u => u.Severity == JobRunSeverities.Warning)?.Count ?? 0, late, stopped);
    }

    /// <summary>The light's colour from the counts and the late jobs.</summary>
    public static JobStatus Combine(int unreviewedErrors, int unreviewedWarnings, IReadOnlyList<LateJob> late, bool heartbeatStopped = false) =>
        new(unreviewedErrors > 0 || heartbeatStopped ? JobRunSeverities.Error : unreviewedWarnings > 0 || late.Count > 0 ? JobRunSeverities.Warning : JobRunSeverities.Ok, unreviewedErrors, unreviewedWarnings, late, heartbeatStopped);
}
