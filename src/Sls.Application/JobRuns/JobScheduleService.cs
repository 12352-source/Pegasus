using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.JobRuns;

/// <param name="LastResult">The job's latest recorded run, for someone who can also see Job Runs.</param>
public sealed record JobScheduleRow(
    string JobName, byte[] RowVersion, string Description, bool IsEnabled, string ScheduleType, TimeOnly? TimeOfDay, int? IntervalMinutes, string When,
    DateTime? NextDue, bool IsRunning, DateTime? LastStarted, bool RunRequested, JobRunRow? LastResult);

public sealed record JobScheduleOverview(IReadOnlyList<JobScheduleRow> Jobs, IReadOnlyList<string> Warnings, DateTime? LastTick, bool HeartbeatStopped, bool CanChange, bool CanRunNow,
    string Provider = SchedulerOptions.Internal, string? NexusProblem = null, IReadOnlyList<string>? NexusActions = null);

/// <summary>
/// The Job Schedule page (R-132 – R-138, docs/02 "JobSchedule and the heartbeat"): what each job does, when it runs, and whether it is on. People with the permission change the time or
/// interval, turn a job on or off, and ask for a run now; the one-minute heartbeat (<see cref="JobSchedulerService"/>) does the starting. Needs any Job Schedule field at I to see it.
/// </summary>
public class JobScheduleService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser, BusinessClock business, NexusScheduler nexus)
{
    private static readonly FieldKey[] Change = [new(nameof(JobSchedule), nameof(JobSchedule.IsEnabled)), new(nameof(JobSchedule), nameof(JobSchedule.ScheduleType)),
        new(nameof(JobSchedule), nameof(JobSchedule.TimeOfDay)), new(nameof(JobSchedule), nameof(JobSchedule.IntervalMinutes))];

    public static bool CanView(PermissionSet p) => p.CanViewPage(FieldCatalog.JobSchedulePage);

    public async Task<bool> CanViewAsync(CancellationToken ct = default) => CanView(await permissions.GetForCurrentUserAsync(ct));

    private TimeZoneInfo Zone => BusinessClock.FindZone(business.ZoneId);

    /// <summary>The next time a schedule is due after <paramref name="afterUtc"/>, in the business time zone.</summary>
    public DateTime NextDue(JobSchedule s, DateTime afterUtc) => JobScheduleRules.NextDueUtc(s.ScheduleType, s.TimeOfDay, s.IntervalMinutes, afterUtc, Zone);

    /// <summary>Adds a row, from the standard schedule, for every job that has none. A job already in the table is never changed. Safe to call again and from two places at once.</summary>
    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var have = await db.JobSchedules.AsNoTracking().Select(s => s.JobName).ToListAsync(ct);
        var missing = JobScheduleRules.Defaults.Where(d => !have.Contains(d.JobName)).ToList();
        if (missing.Count == 0) return;
        foreach (var d in missing)
        {
            var row = new JobSchedule { JobName = d.JobName, IsEnabled = true, ScheduleType = d.ScheduleType, TimeOfDay = d.TimeOfDay, IntervalMinutes = d.IntervalMinutes };
            row.NextDueUtc = NextDue(row, DateTime.UtcNow);
            db.JobSchedules.Add(row);
        }
        try
        {
            using (allowances.Allow(new FieldKey(nameof(JobSchedule), FieldCatalog.CreateField), new FieldKey(nameof(JobSchedule), nameof(JobSchedule.NextDueUtc))))
                await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) { /* another heartbeat or page added them first */ }
    }

    public async Task<JobScheduleOverview> GetAsync(CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!CanView(set)) throw new FieldPermissionException(["view the job schedule"]);
        await EnsureDefaultsAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var schedules = await db.JobSchedules.AsNoTracking().ToListAsync(ct);
        var now = DateTime.UtcNow;
        var canSeeRuns = set.CanViewPage(FieldCatalog.JobRunsPage);
        var rows = new List<JobScheduleRow>();
        foreach (var d in JobScheduleRules.Defaults)
        {
            var s = schedules.FirstOrDefault(x => x.JobName == d.JobName);
            if (s is null) continue;
            JobRunRow? last = null;
            if (canSeeRuns)
            {
                var run = await db.JobRuns.AsNoTracking().Where(r => r.JobName == s.JobName).OrderByDescending(r => r.StartedAtUtc).Select(r => new { r.JobRunId, r.RowVersion, r.JobName, r.Target, r.StartedAtUtc, r.EndedAtUtc, r.ExitCode, r.Severity, r.IsQuiet, r.Summary }).FirstOrDefaultAsync(ct);
                if (run is not null)
                    last = new JobRunRow(run.JobRunId, run.RowVersion, run.JobName, run.Target, business.ToBusinessTime(run.StartedAtUtc), business.ToBusinessTime(run.EndedAtUtc), run.ExitCode, run.Severity, run.IsQuiet, run.Summary, null, null, null);
            }
            rows.Add(new JobScheduleRow(s.JobName, s.RowVersion, d.Description, s.IsEnabled, s.ScheduleType, s.TimeOfDay, s.IntervalMinutes, JobScheduleRules.When(s),
                s.IsEnabled && (nexus.Enabled ? NextDue(s, now) : s.NextDueUtc) is { } due ? business.ToBusinessTime(due) : null, s.RunningSinceUtc is { } since && now - since < JobScheduleRules.StaleRunning,
                s.LastStartedAtUtc is { } started ? business.ToBusinessTime(started) : null, s.RunRequestedAtUtc is not null, last));
        }
        var canChange = Change.All(k => set.CanUpdate(k.Entity, k.Field));
        var canRun = set.CanUpdate(nameof(JobSchedule), nameof(JobSchedule.RunRequestedAtUtc));
        if (nexus.Enabled)
        {
            // Nexus starts the jobs: there is no heartbeat to watch. Pegasus owns the schedule, so anything changed in Nexus is put back (R-147).
            string? problem = null;
            IReadOnlyList<string> actions = [];
            var health = await nexus.HealthAsync(ct);
            if (!health.Ok) problem = health.Problem;
            else
            {
                try { actions = await nexus.ReconcileAsync(schedules, ct); }
                catch (ValidationException ex) { problem = ex.Message; }
            }
            return new JobScheduleOverview(rows, JobScheduleRules.Warnings(schedules), null, false, canChange, canRun, SchedulerOptions.Nexus, problem, actions);
        }
        var lastTick = await db.JobSchedulerStatuses.AsNoTracking().Select(x => x.LastTickAtUtc).FirstOrDefaultAsync(ct);
        return new JobScheduleOverview(rows, JobScheduleRules.Warnings(schedules), lastTick is { } t ? business.ToBusinessTime(t) : null,
            lastTick is { } tick && now - tick > JobScheduleRules.HeartbeatStopped, canChange, canRun);
    }

    /// <summary>
    /// Changes when a job runs, or turns it on or off (R-133, R-135). Needs Job Schedule › Is Enabled, Schedule Type, Time Of Day and Interval Minutes at U for what changes. A job turned on, or
    /// whose schedule changes, waits for its next time: it does not run at once.
    /// </summary>
    public async Task SaveAsync(string jobName, byte[] rowVersion, bool isEnabled, string scheduleType, TimeOnly? timeOfDay, int? intervalMinutes, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (timeOfDay is { } t) timeOfDay = new TimeOnly(t.Hour, t.Minute); // whole minutes
        if (JobScheduleRules.Problem(scheduleType, timeOfDay, intervalMinutes) is { } problem) throw new ValidationException(problem);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.JobSchedules.SingleOrDefaultAsync(s => s.JobName == jobName, ct) ?? throw new ValidationException("This job isn't on the schedule.");
        db.Entry(row).Property(r => r.RowVersion).OriginalValue = rowVersion;
        var changed = new List<string>();
        if (row.IsEnabled != isEnabled) { row.IsEnabled = isEnabled; changed.Add(nameof(JobSchedule.IsEnabled)); }
        if (row.ScheduleType != scheduleType) { row.ScheduleType = scheduleType; changed.Add(nameof(JobSchedule.ScheduleType)); }
        if (row.TimeOfDay != timeOfDay) { row.TimeOfDay = timeOfDay; changed.Add(nameof(JobSchedule.TimeOfDay)); }
        if (row.IntervalMinutes != intervalMinutes) { row.IntervalMinutes = intervalMinutes; changed.Add(nameof(JobSchedule.IntervalMinutes)); }
        if (changed.Count == 0) return;
        var denied = changed.Where(f => !set.CanUpdate(nameof(JobSchedule), f)).Select(FieldCatalog.Humanize).ToList();
        if (denied.Count > 0) throw new FieldPermissionException([$"change the job schedule (Job Schedule › {string.Join(", ", denied)})"]);
        row.NextDueUtc = row.IsEnabled ? NextDue(row, DateTime.UtcNow) : null;
        using (allowances.Allow(new FieldKey(nameof(JobSchedule), nameof(JobSchedule.NextDueUtc)))) await EntityEditing.SaveAsync(db, ct);
        if (!nexus.Enabled) return;
        try
        {
            await nexus.SyncAsync(row, JobScheduleRules.DefaultFor(jobName)?.Description ?? jobName, ct);
        }
        catch (ValidationException ex)
        {
            throw new ValidationException($"{jobName} was saved in Pegasus, but Nexus was not updated, so it still has the old schedule until the problem is fixed. {ex.Message}");
        }
    }

    /// <summary>Asks for a job to be run now (R-133). The next heartbeat, within a minute, starts it. Needs Job Schedule › Run Requested At Utc at U. Works for a job that is off too.</summary>
    public async Task RunNowAsync(string jobName, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(JobSchedule), nameof(JobSchedule.RunRequestedAtUtc))) throw new FieldPermissionException(["run a job now (Job Schedule › Run Requested At Utc)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.JobSchedules.SingleOrDefaultAsync(s => s.JobName == jobName, ct) ?? throw new ValidationException("This job isn't on the schedule.");
        db.Entry(row).Property(r => r.RowVersion).OriginalValue = rowVersion;
        if (row.RunRequestedAtUtc is not null) throw new ValidationException($"{jobName} is already asked for. The next heartbeat starts it.");
        if (row.RunningSinceUtc is { } since && DateTime.UtcNow - since < JobScheduleRules.StaleRunning) throw new ValidationException($"{jobName} is running now.");
        if (nexus.Enabled)
        {
            await nexus.RunNowAsync(jobName, ct); // Nexus starts it through the launcher, which records the run
            return;
        }
        (row.RunRequestedAtUtc, row.RunRequestedByUserId) = (DateTime.UtcNow, currentUser.UserId);
        using (allowances.Allow(new FieldKey(nameof(JobSchedule), nameof(JobSchedule.RunRequestedByUserId)))) await EntityEditing.SaveAsync(db, ct);
    }
}
