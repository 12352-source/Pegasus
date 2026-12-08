using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.JobRuns;

/// <summary>
/// How the heartbeat starts a job (R-132). Today the launcher is started as a child process; in AWS this becomes one ECS task per due job (Q-145). The returned task completes when the job has
/// finished (a process) or at once (a cloud task): the heartbeat waits for all of them before it exits.
/// </summary>
public interface IJobStarter
{
    Task StartAsync(string job, string target, CancellationToken ct);
}

public sealed record TickResult(IReadOnlyList<string> Started, IReadOnlyList<string> Skipped);

/// <summary>
/// The one-minute heartbeat (R-132 – R-137, docs/02 "The heartbeat"): notes that it ticked, adds any missing job rows, and starts every job that is due. A job is claimed with one conditional
/// update, so two heartbeats can't both start it; one that is still running is skipped; one that is more than four hours late is skipped and recorded as a Warning.
/// </summary>
public class JobSchedulerService(IDbContextFactory<SlsDbContext> dbFactory, JobScheduleService schedule, JobRunRecorder recorder, SchedulerOptions scheduler)
{
    /// <param name="starter">How a due job is started.</param>
    /// <param name="target"><c>Test</c> or <c>Dev</c>, passed to the launcher.</param>
    /// <param name="nowUtc">The moment to work from; the real time unless a test says otherwise.</param>
    /// <param name="onlyJobs">Look at only these jobs (a test's own rows); empty or null means every job.</param>
    public async Task<TickResult> TickAsync(IJobStarter starter, string target, string machine, DateTime? nowUtc = null, IReadOnlyCollection<string>? onlyJobs = null, CancellationToken ct = default)
    {
        if (scheduler.UsesNexus) return new TickResult([], []); // Nexus starts the jobs (R-146): this heartbeat does nothing, so a job can never start twice
        var now = nowUtc ?? DateTime.UtcNow;
        await schedule.EnsureDefaultsAsync(ct);
        await NoteTickAsync(now, machine, ct);

        await using var list = await dbFactory.CreateDbContextAsync(ct);
        var names = await list.JobSchedules.AsNoTracking().Where(s => (s.IsEnabled || s.RunRequestedAtUtc != null) && (onlyJobs == null || onlyJobs.Count == 0 || onlyJobs.Contains(s.JobName))).Select(s => s.JobName).ToListAsync(ct);
        var started = new List<string>();
        var skipped = new List<string>();
        var running = new List<Task>();

        foreach (var name in names)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct); // one context per job, so a lost claim can't spoil the others
            var s = await db.JobSchedules.SingleOrDefaultAsync(x => x.JobName == name, ct);
            if (s is null) continue;
            var requested = s.RunRequestedAtUtc is not null;
            var busy = s.RunningSinceUtc is { } since && now - since < JobScheduleRules.StaleRunning;
            var dueBy = s.IsEnabled ? s.NextDueUtc : null;

            if (s.IsEnabled && dueBy is null) // new, or just turned on: wait for the next time, don't run at once
            {
                s.NextDueUtc = schedule.NextDue(s, now);
                if (!await TrySaveAsync(db, ct)) continue;
                dueBy = null;
                if (!requested) continue;
            }
            var scheduledDue = dueBy is { } due && due <= now;
            if (!requested && !scheduledDue) continue;

            if (busy)
            {
                if (scheduledDue && !requested)
                {
                    s.NextDueUtc = schedule.NextDue(s, now);
                    if (await TrySaveAsync(db, ct)) skipped.Add($"{name}: still running, this slot skipped");
                }
                continue; // a Run now request waits until it has finished
            }
            if (scheduledDue && !requested && now - dueBy!.Value > JobScheduleRules.MaxLate)
            {
                var wasDue = dueBy.Value;
                s.NextDueUtc = schedule.NextDue(s, now);
                if (!await TrySaveAsync(db, ct)) continue;
                skipped.Add($"{name}: due {wasDue:yyyy-MM-dd HH:mm} UTC, too late to run");
                await recorder.RecordAsync(new JobRunReport(name, target, null, machine, now, now, 1, false,
                    $"Skipped: it was due at {wasDue:yyyy-MM-dd HH:mm} UTC but the scheduler was not running (it is more than {JobScheduleRules.MaxLate.TotalHours:0} hours late).",
                    $"{name} was due at {wasDue:yyyy-MM-dd HH:mm:ss} UTC. The job scheduler did not start it, and by the time it ran again it was more than {JobScheduleRules.MaxLate.TotalHours:0} hours late, " +
                    "so the run was skipped rather than run at the wrong time of day. Run it now from the Job Schedule page if it is still needed.", null), ct);
                continue;
            }

            // Claim it: the row's version must still match, so two heartbeats can't both start the job.
            (s.RunningSinceUtc, s.LastStartedAtUtc) = (now, now);
            (s.RunRequestedAtUtc, s.RunRequestedByUserId) = (null, null);
            s.NextDueUtc = s.IsEnabled ? schedule.NextDue(s, now) : null;
            if (!await TrySaveAsync(db, ct)) continue;
            started.Add(requested && !scheduledDue ? $"{name} (run now)" : name);
            running.Add(StartOneAsync(starter, name, target, machine, now, ct));
        }
        await Task.WhenAll(running);
        return new TickResult(started, skipped);
    }

    private static async Task<bool> TrySaveAsync(SlsDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException) { return false; } // another heartbeat got there first
    }

    private async Task StartOneAsync(IJobStarter starter, string job, string target, string machine, DateTime claimedAt, CancellationToken ct)
    {
        try
        {
            await starter.StartAsync(job, target, ct);
        }
        catch (Exception ex)
        {
            await recorder.RecordAsync(new JobRunReport(job, target, null, machine, claimedAt, DateTime.UtcNow, 2, false, $"The {job} job could not be started: {ex.Message}", ex.ToString(), null), CancellationToken.None);
        }
        finally
        {
            await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
            await db.JobSchedules.Where(s => s.JobName == job && s.RunningSinceUtc == claimedAt).ExecuteUpdateAsync(u => u.SetProperty(s => s.RunningSinceUtc, (DateTime?)null), CancellationToken.None);
        }
    }

    private async Task NoteTickAsync(DateTime now, string machine, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var updated = await db.JobSchedulerStatuses.Where(x => x.Id == 1).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastTickAtUtc, now).SetProperty(x => x.LastTickMachine, machine), ct);
        if (updated > 0) return;
        try
        {
            db.JobSchedulerStatuses.Add(new JobSchedulerStatus { Id = 1, LastTickAtUtc = now, LastTickMachine = machine });
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) { /* another heartbeat added the row first */ }
    }

    /// <summary>
    /// A launch started by Nexus claims the job (R-149), as the heartbeat does for its own: false when the previous run is still running, so the job is never started twice at once.
    /// Direct update: it is not a change anyone made.
    /// </summary>
    public async Task<bool> TryMarkStartedAsync(string job, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var stale = now - JobScheduleRules.StaleRunning;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var claimed = await db.JobSchedules.Where(s => s.JobName == job && (s.RunningSinceUtc == null || s.RunningSinceUtc < stale))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RunningSinceUtc, now).SetProperty(s => s.LastStartedAtUtc, now), ct);
        if (claimed > 0) return true;
        return !await db.JobSchedules.AnyAsync(s => s.JobName == job, ct); // a job with no row is not guarded (a hand run on a new database)
    }

    /// <summary>Clears a job's "running" mark when its launcher finishes (a scheduled start). Direct update: it is not a change anyone made.</summary>
    public async Task MarkFinishedAsync(string job, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.JobSchedules.Where(s => s.JobName == job).ExecuteUpdateAsync(u => u.SetProperty(s => s.RunningSinceUtc, (DateTime?)null), ct);
    }
}
