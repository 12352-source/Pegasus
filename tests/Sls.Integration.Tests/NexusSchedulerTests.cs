using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.JobRuns;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;
using Sls.Jobs.Run;

namespace Sls.Integration.Tests;

/// <summary>The optional NexusOrchestrator scheduler (R-146 – R-152, Q-171), against a small pretend Nexus that keeps its jobs in memory.</summary>
[Collection(DatabaseCollection.Name)]
public class NexusSchedulerTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const int System = AppUser.SystemUserId;
    private static string NewJob() => "TSN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    public Task InitializeAsync() => RemoveSamplesAsync();
    public Task DisposeAsync() => RemoveSamplesAsync();

    private Task RemoveSamplesAsync() => fixture.AsUser(System, async (_, db) =>
    {
        await db.JobRuns.Where(r => r.JobName.StartsWith("TSN")).ExecuteDeleteAsync();
        await db.JobSchedules.Where(r => r.JobName.StartsWith("TSN")).ExecuteDeleteAsync();
        return 0;
    });

    /// <summary>A pretend Nexus: the few API calls Pegasus makes, with jobs kept in a list.</summary>
    private sealed class FakeNexus : HttpMessageHandler
    {
        public readonly List<Dictionary<string, object?>> Jobs = [];
        public readonly List<string> Calls = [];
        public bool Down, Healthy = true;
        private int _nextId = 1;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("connection refused");
            var path = request.RequestUri!.AbsolutePath.Trim('/');
            Calls.Add($"{request.Method} {path}");
            if (request.Headers.GetValues("X-API-Key").FirstOrDefault() != "key") return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (path == "health") return new HttpResponseMessage(Healthy ? HttpStatusCode.OK : HttpStatusCode.InternalServerError);
            if (path == "api/jobs" && request.Method == HttpMethod.Get) return Json(Jobs);
            var body = request.Content is null ? null : JsonSerializer.Deserialize<Dictionary<string, object?>>(await request.Content.ReadAsStringAsync(ct));
            if (path == "api/jobs" && request.Method == HttpMethod.Post)
            {
                if (Jobs.Any(j => j["name"]?.ToString() == body!["name"]?.ToString())) return new HttpResponseMessage(HttpStatusCode.BadRequest);
                body!["id"] = _nextId++;
                Jobs.Add(body);
                return Json(body, HttpStatusCode.Created);
            }
            var parts = path.Split('/');
            var job = Jobs.FirstOrDefault(j => j["id"]?.ToString() == parts[2]);
            if (job is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (parts.Length == 4 && parts[3] == "run") return Json(new { ok = true });
            if (request.Method == HttpMethod.Delete) { Jobs.Remove(job); return new HttpResponseMessage(HttpStatusCode.NoContent); }
            foreach (var (k, v) in body!) job[k] = v;
            return Json(job);
        }

        private static HttpResponseMessage Json(object o, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json") };
    }

    private static SchedulerOptions NexusOptions() => new() { Provider = SchedulerOptions.Nexus, BaseUrl = "http://nexus.test:8080", ApiKey = "key", CustomerId = 7 };

    private static NexusScheduler Make(FakeNexus fake, SchedulerOptions? options = null) => new(options ?? NexusOptions(), fake);

    private static JobSchedule Row(string job, bool on = true, string type = JobScheduleTypes.Daily) => new()
    {
        JobName = job, IsEnabled = on, ScheduleType = type, TimeOfDay = type == JobScheduleTypes.Daily ? new TimeOnly(0, 15) : null, IntervalMinutes = type == JobScheduleTypes.Interval ? 15 : null,
    };

    // ---- the setting ----

    [Fact]
    public void Provider_is_read_from_the_setting_and_a_wrong_one_is_refused()
    {
        static IConfiguration Config(params (string, string)[] kv) => new ConfigurationBuilder().AddInMemoryCollection(kv.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();
        Assert.False(SchedulerOptions.From(null).UsesNexus);
        Assert.False(SchedulerOptions.From(Config()).UsesNexus);
        var nexus = SchedulerOptions.From(Config(("Scheduler:Provider", "nexus"), ("Scheduler:Nexus:BaseUrl", "http://h:8080 "), ("Scheduler:Nexus:ApiKey", "k"), ("Scheduler:Nexus:CustomerId", "3")));
        Assert.True(nexus.UsesNexus);
        Assert.Equal(("http://h:8080", "k", 3), (nexus.BaseUrl, nexus.ApiKey, nexus.CustomerId));
        Assert.Throws<InvalidOperationException>(() => SchedulerOptions.From(Config(("Scheduler:Provider", "Cron"))));
    }

    [Fact]
    public void A_schedule_row_becomes_a_nexus_job_that_runs_the_pegasus_launcher_with_no_retries()
    {
        using var nexus = Make(new FakeNexus());
        var daily = nexus.Payload(Row("Accrual"), "Interest.");
        Assert.Equal(("Pegasus Accrual", "daily", "00:15", true, 0, 7), ((string)daily["name"]!, (string)daily["schedule_type"]!, (string)daily["schedule_value"]!, (bool)daily["is_enabled"]!, (int)daily["max_retries"]!, (int)daily["customer_id"]!));
        Assert.Contains("Sls.Jobs.Run.exe\" Accrual --nexus --target Test", (string)daily["script_content"]!);
        Assert.Contains("exit $LASTEXITCODE", (string)daily["script_content"]!);
        var interval = nexus.Payload(Row("EndOfDay", on: false, type: JobScheduleTypes.Interval), "x");
        Assert.Equal(("interval", "15m", false), ((string)interval["schedule_type"]!, (string)interval["schedule_value"]!, (bool)interval["is_enabled"]!));
    }

    // ---- the Nexus calls ----

    [Fact]
    public async Task A_job_is_added_then_changed_never_added_twice_and_removed()
    {
        var fake = new FakeNexus();
        using var nexus = Make(fake);
        await nexus.SyncAsync(Row("Accrual"), "Interest.");
        await nexus.SyncAsync(Row("Accrual", on: false), "Interest.");
        Assert.Single(fake.Jobs);
        Assert.Equal(false, ((JsonElement)fake.Jobs[0]["is_enabled"]!).GetBoolean());
        await nexus.RunNowAsync("Accrual");
        Assert.Contains($"POST api/jobs/{fake.Jobs[0]["id"]}/run", fake.Calls);
        await nexus.RemoveAsync("Accrual");
        await nexus.RemoveAsync("Accrual"); // already gone is fine
        Assert.Empty(fake.Jobs);
        await Assert.ThrowsAsync<ValidationException>(() => nexus.RunNowAsync("Accrual")); // not in Nexus
    }

    [Fact]
    public async Task Reconcile_adds_what_is_missing_puts_back_what_was_changed_in_nexus_and_leaves_other_jobs_alone()
    {
        var fake = new FakeNexus();
        using var nexus = Make(fake);
        var rows = new[] { Row("Accrual"), Row("Billing") };
        await nexus.SyncAsync(rows[0], "x");
        Assert.Single(await nexus.ReconcileAsync(rows)); // Billing was missing
        Assert.Empty(await nexus.ReconcileAsync(rows)); // now both match

        fake.Jobs.First(j => j["name"]?.ToString() == "Pegasus Accrual")["schedule_value"] = JsonSerializer.SerializeToElement("09:00"); // someone edited it in Nexus
        fake.Jobs.Add(new() { ["id"] = 99, ["name"] = "Somebody else's job", ["is_enabled"] = true });
        var done = await nexus.ReconcileAsync(rows);
        Assert.Equal(["Accrual: put back to Pegasus's schedule"], done);
        Assert.Equal("00:15", fake.Jobs.First(j => j["name"]?.ToString() == "Pegasus Accrual")["schedule_value"]?.ToString());
        Assert.Equal(3, fake.Jobs.Count); // the other job is untouched
    }

    [Fact]
    public async Task A_wrong_key_or_nexus_being_down_gives_a_readable_problem()
    {
        var fake = new FakeNexus();
        using var wrong = new NexusScheduler(NexusOptions().WithKey("bad"), fake);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => wrong.SyncAsync(Row("Accrual"), "x"));
        Assert.Contains("refused", ex.Message);
        fake.Down = true;
        using var down = Make(fake);
        Assert.Contains("does not answer", (await Assert.ThrowsAsync<ValidationException>(() => down.SyncAsync(Row("Accrual"), "x"))).Message);
        var health = await down.HealthAsync();
        Assert.False(health.Ok);
        Assert.True((await new NexusScheduler(new SchedulerOptions()).HealthAsync()).Ok); // not using Nexus: nothing to watch
    }

    // ---- the page's service ----

    private Task<T> WithServiceAsync<T>(NexusScheduler nexus, Func<JobScheduleService, Task<T>> action) => fixture.AsUser(System, (sp, _) => action(new JobScheduleService(
        sp.GetRequiredService<IDbContextFactory<SlsDbContext>>(), sp.GetRequiredService<IFieldPermissionService>(), sp.GetRequiredService<SaveAllowances>(),
        sp.GetRequiredService<ICurrentUser>(), sp.GetRequiredService<BusinessClock>(), nexus)));

    private Task AddRowAsync(string job) => fixture.AsUser(System, async (_, db) =>
    {
        db.JobSchedules.Add(new JobSchedule { JobName = job, ScheduleType = JobScheduleTypes.Daily, TimeOfDay = new TimeOnly(1, 0) });
        await db.SaveChangesAsync();
        return 0;
    });

    private Task<JobSchedule> RowAsync(string job) => fixture.AsUser(System, (_, db) => db.JobSchedules.AsNoTracking().SingleAsync(s => s.JobName == job));

    [Fact]
    public async Task Saving_a_schedule_changes_the_job_in_nexus_too()
    {
        var job = NewJob();
        await AddRowAsync(job);
        var fake = new FakeNexus();
        using var nexus = Make(fake);
        var row = await RowAsync(job);
        await WithServiceAsync(nexus, async s => { await s.SaveAsync(job, row.RowVersion, true, JobScheduleTypes.Interval, null, 30); return 0; });
        var pushed = Assert.Single(fake.Jobs);
        Assert.Equal(("interval", "30m"), (((JsonElement)pushed["schedule_type"]!).GetString(), ((JsonElement)pushed["schedule_value"]!).GetString()));
        Assert.Equal(30, (await RowAsync(job)).IntervalMinutes);
    }

    [Fact]
    public async Task When_nexus_cannot_be_updated_the_change_is_still_kept_and_the_message_says_so()
    {
        var job = NewJob();
        await AddRowAsync(job);
        var fake = new FakeNexus { Down = true };
        using var nexus = Make(fake);
        var row = await RowAsync(job);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => WithServiceAsync(nexus, async s => { await s.SaveAsync(job, row.RowVersion, false, JobScheduleTypes.Daily, new TimeOnly(2, 0), null); return 0; }));
        Assert.Contains("saved in Pegasus, but Nexus was not updated", ex.Message);
        var saved = await RowAsync(job);
        Assert.False(saved.IsEnabled);
        Assert.Equal(new TimeOnly(2, 0), saved.TimeOfDay);
    }

    [Fact]
    public async Task Run_now_asks_nexus_to_run_the_job_and_does_not_leave_a_request_for_the_heartbeat()
    {
        var job = NewJob();
        await AddRowAsync(job);
        var fake = new FakeNexus();
        using var nexus = Make(fake);
        var row = await RowAsync(job);
        await WithServiceAsync(nexus, async s => { await s.SaveAsync(job, row.RowVersion, true, JobScheduleTypes.Daily, new TimeOnly(1, 5), null); return 0; });
        row = await RowAsync(job);
        await WithServiceAsync(nexus, async s => { await s.RunNowAsync(job, row.RowVersion); return 0; });
        Assert.Contains(fake.Calls, c => c.EndsWith("/run"));
        Assert.Null((await RowAsync(job)).RunRequestedAtUtc);
    }

    // ---- the heartbeat, the light and the launcher ----

    [Fact]
    public async Task The_heartbeat_does_nothing_when_nexus_is_the_scheduler()
    {
        var job = NewJob();
        await fixture.AsUser(System, async (_, db) =>
        {
            db.JobSchedules.Add(new JobSchedule { JobName = job, ScheduleType = JobScheduleTypes.Interval, IntervalMinutes = 15, NextDueUtc = DateTime.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();
            return 0;
        });
        var starts = new List<string>();
        var result = await fixture.AsUser(System, (sp, _) => new JobSchedulerService(sp.GetRequiredService<IDbContextFactory<SlsDbContext>>(), sp.GetRequiredService<JobScheduleService>(),
            sp.GetRequiredService<JobRunRecorder>(), NexusOptions()).TickAsync(new Starter(starts), "Test", "BOX", DateTime.UtcNow, [job]));
        Assert.Empty(result.Started);
        Assert.Empty(starts);
    }

    private sealed class Starter(List<string> starts) : IJobStarter
    {
        public Task StartAsync(string job, string target, CancellationToken ct) { starts.Add(job); return Task.CompletedTask; }
    }

    [Fact]
    public async Task The_status_light_goes_red_when_nexus_does_not_answer()
    {
        var fake = new FakeNexus { Healthy = false };
        using var nexus = Make(fake);
        var status = await fixture.AsUser(System, (sp, _) => new JobRunService(sp.GetRequiredService<IDbContextFactory<SlsDbContext>>(), sp.GetRequiredService<IFieldPermissionService>(),
            sp.GetRequiredService<SaveAllowances>(), sp.GetRequiredService<ICurrentUser>(), sp.GetRequiredService<BusinessClock>(), nexus).StatusAsync());
        Assert.True(status.HeartbeatStopped);
        Assert.Equal(JobRunSeverities.Error, status.Severity);
    }

    [Fact]
    public async Task A_warning_is_reported_to_nexus_as_success_and_an_overlapping_start_is_skipped()
    {
        var job = NewJob();
        var root = Path.Combine(Path.GetTempPath(), $"sls-nexus-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            await AddRowAsync(job);
            LaunchOptions Options(string command) => new(job, "Test", false, root, "powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", command], true);
            Task<int> Launch(LaunchOptions o) => fixture.AsUser(System, async (sp, _) => await JobLauncher.RunAsync(o, sp.GetRequiredService<JobRunRecorder>(), sp.GetRequiredService<JobSchedulerService>()));

            Assert.Equal(0, await Launch(Options("Write-Output 'two to check'; exit 1"))); // a Warning: Nexus is told 0
            var run = await fixture.AsUser(System, (_, db) => db.JobRuns.AsNoTracking().SingleAsync(r => r.JobName == job));
            Assert.Equal((1, JobRunSeverities.Warning), (run.ExitCode, run.Severity)); // Pegasus's own log still says Warning
            Assert.Null((await RowAsync(job)).RunningSinceUtc);
            Assert.NotNull((await RowAsync(job)).LastStartedAtUtc);

            Assert.Equal(2, await Launch(Options("exit 2"))); // a real failure stays a failure

            await fixture.AsUser(System, async (_, db) => { await db.JobSchedules.Where(s => s.JobName == job).ExecuteUpdateAsync(u => u.SetProperty(s => s.RunningSinceUtc, DateTime.UtcNow)); return 0; });
            Assert.Equal(0, await Launch(Options("exit 2"))); // still running from before: this start is skipped, not run
            Assert.Equal(2, await fixture.AsUser(System, (_, db) => db.JobRuns.CountAsync(r => r.JobName == job)));
        }
        finally { Directory.Delete(root, true); }
    }
}

internal static class SchedulerOptionsExtensions
{
    public static SchedulerOptions WithKey(this SchedulerOptions o, string key) { o.ApiKey = key; return o; }
}
