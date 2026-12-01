using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.JobRuns;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The job schedule and the heartbeat (R-132 – R-138): the time arithmetic (daylight saving too), the page's service and its permissions, and the heartbeat's claims and skips.</summary>
[Collection(DatabaseCollection.Name)]
public class JobScheduleTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const int System = AppUser.SystemUserId;
    private static readonly TimeZoneInfo Chicago = BusinessClock.FindZone("America/Chicago");
    private static DateTime Utc(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    // ---- the time arithmetic ----

    [Fact]
    public void A_daily_job_is_next_due_at_its_time_in_the_business_time_zone()
    {
        // 2026-12-01 05:00 UTC is 23:00 on 11-30 in Chicago (UTC-6): the next 00:15 is 06:15 UTC that morning, and after that the next day's.
        Assert.Equal(Utc(2026, 12, 1, 6, 15), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(0, 15), null, Utc(2026, 12, 1, 5, 0), Chicago));
        Assert.Equal(Utc(2026, 12, 2, 6, 15), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(0, 15), null, Utc(2026, 12, 1, 6, 15), Chicago)); // strictly after
        Assert.Equal(Utc(2026, 7, 1, 5, 15), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(0, 15), null, Utc(2026, 6, 30, 12, 0), Chicago));   // summer: UTC-5
    }

    [Fact]
    public void A_daily_time_that_does_not_exist_runs_after_the_gap_and_one_that_happens_twice_runs_once()
    {
        // 2027-03-14: the clocks go from 02:00 to 03:00, so 02:30 doesn't exist. It runs at 03:00 CDT = 08:00 UTC.
        Assert.Equal(Utc(2027, 3, 14, 8, 0), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(2, 30), null, Utc(2027, 3, 14, 6, 0), Chicago));
        // The next day it is back to 02:30 CDT = 07:30 UTC.
        Assert.Equal(Utc(2027, 3, 15, 7, 30), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(2, 30), null, Utc(2027, 3, 14, 8, 0), Chicago));
        // 2027-11-07: the clocks go back from 02:00 to 01:00, so 01:30 happens twice. The first, 01:30 CDT = 06:30 UTC.
        Assert.Equal(Utc(2027, 11, 7, 6, 30), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(1, 30), null, Utc(2027, 11, 7, 5, 0), Chicago));
        // Once it has run, the repeat at 07:30 UTC (01:30 CST) isn't another run: the next is the following night.
        Assert.Equal(Utc(2027, 11, 8, 7, 30), JobScheduleRules.NextDueUtc(JobScheduleTypes.Daily, new(1, 30), null, Utc(2027, 11, 7, 6, 30), Chicago));
    }

    [Fact]
    public void An_interval_job_runs_every_so_many_minutes_from_local_midnight()
    {
        Assert.Equal(Utc(2026, 12, 1, 6, 15), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 15, Utc(2026, 12, 1, 6, 7), Chicago));  // 00:07 local -> 00:15
        Assert.Equal(Utc(2026, 12, 1, 6, 30), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 15, Utc(2026, 12, 1, 6, 15), Chicago)); // strictly after
        Assert.Equal(Utc(2026, 12, 2, 6, 0), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 15, Utc(2026, 12, 2, 5, 55), Chicago));  // 23:55 local -> midnight
        Assert.Equal(Utc(2026, 12, 1, 6, 0), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 1440, Utc(2026, 12, 1, 5, 0), Chicago)); // once a day, at midnight
        // On the day the clocks go forward, the slots in the gap don't exist: after 01:45 local the next is 03:00 local (08:00 UTC), then 03:15.
        Assert.Equal(Utc(2027, 3, 14, 8, 0), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 15, Utc(2027, 3, 14, 7, 45), Chicago));
        Assert.Equal(Utc(2027, 3, 14, 8, 15), JobScheduleRules.NextDueUtc(JobScheduleTypes.Interval, null, 15, Utc(2027, 3, 14, 8, 0), Chicago));
    }

    [Theory]
    [InlineData(JobScheduleTypes.Daily, "00:15", null, null)]
    [InlineData(JobScheduleTypes.Daily, null, null, "Enter the time of day.")]
    [InlineData(JobScheduleTypes.Daily, "00:15", 15, "A daily job has a time of day, not an interval.")]
    [InlineData(JobScheduleTypes.Interval, null, 15, null)]
    [InlineData(JobScheduleTypes.Interval, null, 4, "Minutes between runs must be from 5 to 1440.")]
    [InlineData(JobScheduleTypes.Interval, null, 1441, "Minutes between runs must be from 5 to 1440.")]
    [InlineData(JobScheduleTypes.Interval, null, null, "Enter how many minutes between runs.")]
    [InlineData(JobScheduleTypes.Interval, "00:15", 15, "An interval job has minutes between runs, not a time of day.")]
    [InlineData("WEEKLY", null, null, "Choose daily or every so many minutes.")]
    public void A_schedule_is_checked(string type, string? time, int? minutes, string? problem) =>
        Assert.Equal(problem, JobScheduleRules.Problem(type, time is null ? null : TimeOnly.Parse(time), minutes));

    private static List<JobSchedule> Standard() => JobScheduleRules.Defaults.Select(d => new JobSchedule
    {
        JobName = d.JobName, IsEnabled = true, ScheduleType = d.ScheduleType, TimeOfDay = d.TimeOfDay, IntervalMinutes = d.IntervalMinutes,
    }).ToList();

    [Fact]
    public void The_standard_schedule_has_no_warnings_and_the_page_warns_without_blocking()
    {
        Assert.Empty(JobScheduleRules.Warnings(Standard()));

        var outOfOrder = Standard();
        outOfOrder.Single(s => s.JobName == "Billing").TimeOfDay = new(0, 30); // before the interest run at 00:15? no: before late fees at 00:45, forgiveness at 00:55
        var w = JobScheduleRules.Warnings(outOfOrder);
        Assert.Contains(w, x => x.Contains("Billing (00:30) should run after Delinquency (00:45)"));
        Assert.Contains(w, x => x.Contains("Billing (00:30) should run after Forgiveness (00:55)"));

        var off = Standard();
        off.Single(s => s.JobName == "Accrual").IsEnabled = false;
        Assert.Contains(JobScheduleRules.Warnings(off), x => x == "Accrual is off. Interest is not being charged.");

        var interval = Standard();
        (interval.Single(s => s.JobName == "Letters").ScheduleType, interval.Single(s => s.JobName == "Letters").TimeOfDay, interval.Single(s => s.JobName == "Letters").IntervalMinutes) = (JobScheduleTypes.Interval, null, 60);
        Assert.Contains(JobScheduleRules.Warnings(interval), x => x.Contains("Letters is not a daily job"));
    }

    // ---- the heartbeat ----

    /// <summary>Rows this test class makes are named TST + 10 characters, so they are easy to find and remove, and never touch the real jobs' rows.</summary>
    private static string NewJob() => "TST" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    public Task InitializeAsync() => RemoveSamplesAsync();

    public Task DisposeAsync() => RemoveSamplesAsync();

    private Task RemoveSamplesAsync() => fixture.AsUser(System, async (_, db) =>
    {
        await db.JobSchedules.Where(s => s.JobName.StartsWith("TST")).ExecuteDeleteAsync();
        await db.JobRuns.Where(r => r.JobName.StartsWith("TST")).ExecuteDeleteAsync();
        await db.JobSchedulerStatuses.ExecuteDeleteAsync(); // the status row is only the heartbeat's; none is left behind to make a real light say the scheduler stopped
        return 0;
    });

    private sealed class FakeStarter(Func<string, Task>? action = null) : IJobStarter
    {
        public List<string> Started { get; } = [];
        public Task StartAsync(string job, string target, CancellationToken ct)
        {
            lock (Started) Started.Add(job);
            return action?.Invoke(job) ?? Task.CompletedTask;
        }
    }

    private Task AddRowAsync(string job, bool enabled = true, DateTime? nextDue = null, DateTime? runningSince = null, bool runRequested = false, string type = JobScheduleTypes.Daily) =>
        fixture.AsUser(System, async (_, db) =>
        {
            db.JobSchedules.Add(new JobSchedule
            {
                JobName = job, IsEnabled = enabled, ScheduleType = type, TimeOfDay = type == JobScheduleTypes.Daily ? new TimeOnly(0, 15) : null, IntervalMinutes = type == JobScheduleTypes.Interval ? 15 : null,
                NextDueUtc = nextDue, RunningSinceUtc = runningSince, RunRequestedAtUtc = runRequested ? DateTime.UtcNow : null, RunRequestedByUserId = runRequested ? System : null,
            });
            await db.SaveChangesAsync();
            return 0;
        });

    private Task<JobSchedule> RowAsync(string job) => fixture.AsUser(System, (_, db) => db.JobSchedules.AsNoTracking().SingleAsync(s => s.JobName == job));

    private Task<TickResult> TickAsync(FakeStarter starter, DateTime now, params string[] only) =>
        fixture.AsUser(System, async (sp, _) =>
        {
            // Only this test's own rows are looked at: the real jobs' rows on the shared database must not be started or moved by a test.
            return await sp.GetRequiredService<JobSchedulerService>().TickAsync(starter, "Test", "TESTBOX", now, only);
        });


    [Fact]
    public async Task A_job_that_is_due_is_claimed_and_started_once_and_its_next_time_moves_on()
    {
        var job = NewJob();
        var now = DateTime.UtcNow;
        await AddRowAsync(job, nextDue: now.AddMinutes(-1));
        var starter = new FakeStarter();
        var first = await TickAsync(starter, now, job);
        Assert.Contains(job, first.Started);
        Assert.Equal([job], starter.Started);
        var row = await RowAsync(job);
        Assert.Null(row.RunningSinceUtc); // the starter finished at once, so the heartbeat cleared the mark
        Assert.True(row.NextDueUtc > now);
        Assert.NotNull(row.LastStartedAtUtc);

        await TickAsync(starter, now, job); // the same minute again: not due any more
        Assert.Single(starter.Started);
    }

    [Fact]
    public async Task A_job_not_yet_due_a_disabled_job_and_a_new_job_are_not_started()
    {
        var (later, off, fresh) = (NewJob(), NewJob(), NewJob());
        var now = DateTime.UtcNow;
        await AddRowAsync(later, nextDue: now.AddHours(1));
        await AddRowAsync(off, enabled: false, nextDue: now.AddMinutes(-5));
        await AddRowAsync(fresh, nextDue: null); // no next time yet: the heartbeat works it out and waits
        var starter = new FakeStarter();
        await TickAsync(starter, now, later, off, fresh);
        Assert.Empty(starter.Started);
        Assert.NotNull((await RowAsync(fresh)).NextDueUtc);
        Assert.True((await RowAsync(fresh)).NextDueUtc > now);
    }

    [Fact]
    public async Task Run_now_starts_the_job_even_when_it_is_off_and_clears_the_request()
    {
        var job = NewJob();
        await AddRowAsync(job, enabled: false, runRequested: true);
        var starter = new FakeStarter();
        var result = await TickAsync(starter, DateTime.UtcNow, job);
        Assert.Contains($"{job} (run now)", result.Started);
        var row = await RowAsync(job);
        Assert.Null(row.RunRequestedAtUtc);
        Assert.Null(row.NextDueUtc); // it is still off
        await TickAsync(starter, DateTime.UtcNow, job);
        Assert.Single(starter.Started);
    }

    [Fact]
    public async Task A_run_that_is_more_than_four_hours_late_is_skipped_and_recorded_as_a_warning()
    {
        var job = NewJob();
        var now = DateTime.UtcNow;
        await AddRowAsync(job, nextDue: now.AddHours(-5));
        var starter = new FakeStarter();
        var result = await TickAsync(starter, now, job);
        Assert.Empty(starter.Started);
        Assert.Contains(result.Skipped, s => s.StartsWith(job));
        Assert.True((await RowAsync(job)).NextDueUtc > now);
        var run = await fixture.AsUser(System, (_, db) => db.JobRuns.AsNoTracking().SingleAsync(r => r.JobName == job));
        Assert.Equal((1, JobRunSeverities.Warning), (run.ExitCode, run.Severity));
        Assert.Contains("Skipped", run.Summary);

        // Three hours late is still run (a scheduler that was down a short while).
        var late = NewJob();
        await AddRowAsync(late, nextDue: now.AddHours(-3));
        await TickAsync(starter, now, late);
        Assert.Contains(late, starter.Started);
    }

    [Fact]
    public async Task A_job_still_running_is_skipped_and_a_run_now_request_waits_for_it()
    {
        var running = NewJob();
        var now = DateTime.UtcNow;
        await AddRowAsync(running, nextDue: now.AddMinutes(-1), runningSince: now.AddMinutes(-20));
        var starter = new FakeStarter();
        var result = await TickAsync(starter, now, running);
        Assert.Empty(starter.Started);
        Assert.Contains(result.Skipped, s => s.Contains("still running"));
        Assert.True((await RowAsync(running)).NextDueUtc > now); // this slot is dropped

        var waiting = NewJob();
        await AddRowAsync(waiting, enabled: false, runningSince: now.AddMinutes(-20), runRequested: true);
        await TickAsync(starter, now, waiting);
        Assert.Empty(starter.Started);
        Assert.NotNull((await RowAsync(waiting)).RunRequestedAtUtc); // still asked for: it runs when the other run has finished

        var stale = NewJob(); // a "running" mark from a launcher that died, older than 3 hours, is ignored
        await AddRowAsync(stale, nextDue: now.AddMinutes(-1), runningSince: now.AddHours(-4));
        await TickAsync(starter, now, stale);
        Assert.Contains(stale, starter.Started);
    }

    [Fact]
    public async Task Two_heartbeats_at_the_same_moment_start_a_job_only_once()
    {
        var job = NewJob();
        var now = DateTime.UtcNow;
        await AddRowAsync(job, nextDue: now.AddMinutes(-1));
        var starter = new FakeStarter(async _ => await Task.Delay(300)); // a job that takes a moment, so the second heartbeat sees it claimed
        await Task.WhenAll(TickAsync(starter, now, job), TickAsync(starter, now, job), TickAsync(starter, now, job));
        Assert.Single(starter.Started);
    }

    [Fact]
    public async Task A_job_that_cannot_be_started_is_recorded_as_an_error_and_not_left_running()
    {
        var job = NewJob();
        var now = DateTime.UtcNow;
        await AddRowAsync(job, nextDue: now.AddMinutes(-1));
        await TickAsync(new FakeStarter(_ => throw new InvalidOperationException("no such launcher")), now, job);
        var run = await fixture.AsUser(System, (_, db) => db.JobRuns.AsNoTracking().SingleAsync(r => r.JobName == job));
        Assert.Equal((2, JobRunSeverities.Error), (run.ExitCode, run.Severity));
        Assert.Contains("could not be started", run.Summary);
        Assert.Null((await RowAsync(job)).RunningSinceUtc);
    }

    [Fact]
    public async Task The_launcher_clearing_a_run_lets_the_next_slot_start()
    {
        var job = NewJob();
        await AddRowAsync(job, runningSince: DateTime.UtcNow.AddMinutes(-5));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<JobSchedulerService>().MarkFinishedAsync(job); return 0; });
        Assert.Null((await RowAsync(job)).RunningSinceUtc);
    }

    [Fact]
    public async Task The_status_light_goes_red_when_the_heartbeat_has_stopped()
    {
        var job = NewJob();
        await TickAsync(new FakeStarter(), DateTime.UtcNow, job); // the heartbeat ticks now
        Assert.False((await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<JobRunService>().StatusAsync())).HeartbeatStopped);

        await fixture.AsUser(System, async (_, db) =>
        {
            await db.JobSchedulerStatuses.ExecuteUpdateAsync(u => u.SetProperty(s => s.LastTickAtUtc, DateTime.UtcNow.AddMinutes(-11)));
            return 0;
        });
        var status = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<JobRunService>().StatusAsync());
        Assert.True(status.HeartbeatStopped);
        Assert.Equal(JobRunSeverities.Error, status.Severity);
        Assert.Contains("the job scheduler has stopped", status.Text);
    }

    // ---- the page's service and its permissions ----

    private Task<T> ScheduleAsync<T>(int user, Func<JobScheduleService, Task<T>> action) => fixture.AsUser(user, (sp, _) => action(sp.GetRequiredService<JobScheduleService>()));

    private async Task<int> UserWithAsync(params (string Field, string Access)[] grants) => await fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"js-{Guid.NewGuid():N}@example.test", DisplayName = "Schedule tester" };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = nameof(JobSchedule), FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private static readonly (string, string)[] ChangeGrants =
    [
        (nameof(JobSchedule.IsEnabled), AccessLevels.Update), (nameof(JobSchedule.ScheduleType), AccessLevels.Update),
        (nameof(JobSchedule.TimeOfDay), AccessLevels.Update), (nameof(JobSchedule.IntervalMinutes), AccessLevels.Update),
    ];

    [Fact]
    public async Task The_page_lists_every_job_with_its_schedule_and_adds_missing_rows()
    {
        var overview = await ScheduleAsync(System, s => s.GetAsync());
        Assert.Equal(JobScheduleRules.Defaults.Select(d => d.JobName), overview.Jobs.Select(j => j.JobName));
        Assert.All(overview.Jobs, j => Assert.False(string.IsNullOrEmpty(j.When)));
        Assert.True(overview.CanChange && overview.CanRunNow); // SYSTEM
    }

    [Fact]
    public async Task Viewing_changing_and_running_now_each_need_their_own_permission()
    {
        var job = NewJob();
        await AddRowAsync(job, nextDue: DateTime.UtcNow.AddHours(1));
        var row = await RowAsync(job);
        var nobody = await UserWithAsync();
        var viewer = await UserWithAsync((nameof(JobSchedule.NextDueUtc), AccessLevels.Inquiry));
        var changer = await UserWithAsync([(nameof(JobSchedule.NextDueUtc), AccessLevels.Inquiry), .. ChangeGrants]);
        var runner = await UserWithAsync((nameof(JobSchedule.NextDueUtc), AccessLevels.Inquiry), (nameof(JobSchedule.RunRequestedAtUtc), AccessLevels.Update));

        await Assert.ThrowsAsync<FieldPermissionException>(() => ScheduleAsync(nobody, s => s.GetAsync()));
        var seen = await ScheduleAsync(viewer, s => s.GetAsync());
        Assert.False(seen.CanChange || seen.CanRunNow);
        await Assert.ThrowsAsync<FieldPermissionException>(() => ScheduleAsync(viewer, async s => { await s.SaveAsync(job, row.RowVersion, false, JobScheduleTypes.Daily, new(1, 0), null); return 0; }));
        await Assert.ThrowsAsync<FieldPermissionException>(() => ScheduleAsync(viewer, async s => { await s.RunNowAsync(job, row.RowVersion); return 0; }));
        await Assert.ThrowsAsync<FieldPermissionException>(() => ScheduleAsync(runner, async s => { await s.SaveAsync(job, row.RowVersion, false, JobScheduleTypes.Daily, new(1, 0), null); return 0; }));
        await Assert.ThrowsAsync<FieldPermissionException>(() => ScheduleAsync(changer, async s => { await s.RunNowAsync(job, row.RowVersion); return 0; }));
        Assert.True((await ScheduleAsync(changer, s => s.GetAsync())).CanChange);
        Assert.True((await ScheduleAsync(runner, s => s.GetAsync())).CanRunNow);
    }

    [Fact]
    public async Task Changing_a_schedule_works_out_the_next_time_and_turning_a_job_off_clears_it()
    {
        var job = NewJob();
        await AddRowAsync(job, nextDue: DateTime.UtcNow.AddHours(1));
        var changer = await UserWithAsync([(nameof(JobSchedule.NextDueUtc), AccessLevels.Inquiry), .. ChangeGrants]);

        var v1 = (await RowAsync(job)).RowVersion;
        await Assert.ThrowsAsync<ValidationException>(() => ScheduleAsync(changer, async s => { await s.SaveAsync(job, v1, true, JobScheduleTypes.Interval, null, 3); return 0; })); // 3 minutes is too often
        await ScheduleAsync(changer, async s => { await s.SaveAsync(job, v1, true, JobScheduleTypes.Interval, null, 30); return 0; });
        var changed = await RowAsync(job);
        Assert.Equal((JobScheduleTypes.Interval, (TimeOnly?)null, (int?)30), (changed.ScheduleType, changed.TimeOfDay, changed.IntervalMinutes));
        Assert.True(changed.NextDueUtc > DateTime.UtcNow);
        Assert.Equal(changer, changed.UpdatedByUserId); // the change history says who

        await ScheduleAsync(changer, async s => { await s.SaveAsync(job, changed.RowVersion, false, JobScheduleTypes.Interval, null, 30); return 0; });
        var off = await RowAsync(job);
        Assert.False(off.IsEnabled);
        Assert.Null(off.NextDueUtc);

        // Turned on again, it waits for its next time and does not run at once.
        await ScheduleAsync(changer, async s => { await s.SaveAsync(job, off.RowVersion, true, JobScheduleTypes.Daily, new(2, 5), null); return 0; });
        var on = await RowAsync(job);
        Assert.True(on.IsEnabled && on.NextDueUtc > DateTime.UtcNow);
        Assert.Equal(new TimeOnly(2, 5), on.TimeOfDay);
    }

    [Fact]
    public async Task Run_now_is_asked_for_once_and_not_while_the_job_is_running()
    {
        var idle = NewJob();
        var busy = NewJob();
        await AddRowAsync(idle, nextDue: DateTime.UtcNow.AddHours(1));
        await AddRowAsync(busy, nextDue: DateTime.UtcNow.AddHours(1), runningSince: DateTime.UtcNow.AddMinutes(-2));
        var runner = await UserWithAsync((nameof(JobSchedule.NextDueUtc), AccessLevels.Inquiry), (nameof(JobSchedule.RunRequestedAtUtc), AccessLevels.Update));

        var v = (await RowAsync(idle)).RowVersion;
        await ScheduleAsync(runner, async s => { await s.RunNowAsync(idle, v); return 0; });
        var asked = await RowAsync(idle);
        Assert.NotNull(asked.RunRequestedAtUtc);
        Assert.Equal(runner, asked.RunRequestedByUserId);
        await Assert.ThrowsAsync<ValidationException>(() => ScheduleAsync(runner, async s => { await s.RunNowAsync(idle, asked.RowVersion); return 0; })); // already asked for

        var b = (await RowAsync(busy)).RowVersion;
        var ex = await Assert.ThrowsAsync<ValidationException>(() => ScheduleAsync(runner, async s => { await s.RunNowAsync(busy, b); return 0; }));
        Assert.Contains("running now", ex.Message);
    }
}
