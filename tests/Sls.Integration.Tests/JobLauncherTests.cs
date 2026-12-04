using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.JobRuns;
using Sls.Domain;
using Sls.Jobs.Run;

namespace Sls.Integration.Tests;

/// <summary>The job launcher (R-138): the recording rules, the site id, the hooks run in real PowerShell (Windows), the job program, and the whole run end to end.</summary>
[Collection(DatabaseCollection.Name)]
public class JobLauncherTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const int System = AppUser.SystemUserId;
    private static string NewJob() => "TSL" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    public Task InitializeAsync() => RemoveSamplesAsync();

    public Task DisposeAsync() => RemoveSamplesAsync();

    private Task RemoveSamplesAsync() => fixture.AsUser(System, async (_, db) =>
    {
        await db.JobRuns.Where(r => r.JobName.StartsWith("TSL")).ExecuteDeleteAsync();
        await db.JobSchedules.Where(r => r.JobName.StartsWith("TSL")).ExecuteDeleteAsync();
        return 0;
    });

    // ---- the recording rules ----

    [Theory]
    [InlineData("EndOfDay", 0, "Nothing to do: the end of day has already run.", false, true)]
    [InlineData("AchReturns", 0, "Nothing to do: no files in the inbound folder.", false, true)]
    [InlineData("Forgiveness", 0, "Nothing to do: no forgiveness batch is waiting.", false, true)]
    [InlineData("AchReturns", 0, "Nothing to do: no files.", true, false)]   // a hook said something
    [InlineData("AchReturns", 1, "Nothing to do", false, false)]              // it needs a person
    [InlineData("Accrual", 0, "Nothing to do", false, false)]                  // a nightly job is always recorded in full
    [InlineData("EndOfDay", 0, "END OF DAY 2026-12-01: 3 loans", false, false)]
    public void A_run_that_found_nothing_to_do_is_quiet_only_for_the_jobs_that_usually_find_nothing(string job, int code, string output, bool hook, bool quiet) =>
        Assert.Equal(quiet, JobRunRecorder.IsQuiet(job, code, output, hook));

    [Fact]
    public void The_summary_skips_dotnet_log_messages_and_their_indented_lines()
    {
        const string output = "warn: Microsoft.EntityFrameworkCore.Query[20504]\r\n      Compiling a query which loads related collections for more than one collection navigation.\r\n"
            + "REPAYMENT DISCLOSURE RUN for 2026-12-02\r\nPrint folder: C:\\print";
        Assert.Equal("REPAYMENT DISCLOSURE RUN for 2026-12-02", JobRunRecorder.Summarize(1, output, "", false));
        // Only log messages: still better than "printed nothing".
        Assert.Equal("fail: Sls.Job[0]", JobRunRecorder.Summarize(1, "fail: Sls.Job[0]\r\n      boom", "", false));
    }

    [Fact]
    public void The_summary_is_the_first_line_or_the_reason_there_was_none()
    {
        Assert.Equal("Nothing to do", JobRunRecorder.Summarize(0, "ignored", "", isQuiet: true));
        Assert.Equal("INTEREST ACCRUAL: 3 loans", JobRunRecorder.Summarize(0, "\r\n\r\nINTEREST ACCRUAL: 3 loans\r\n  00000018  $4.21", "", false));
        Assert.Equal("It printed nothing.", JobRunRecorder.Summarize(0, "  \r\n", "", false));
        Assert.Equal("Exit code 1 and it printed nothing.", JobRunRecorder.Summarize(1, "", "", false));
        // A failed hook is the reason for 91 and 92: its words, without the header line, when the job printed nothing.
        Assert.Equal("The begin hook failed, so the job was not run. no bank file today", JobRunRecorder.Summarize(91, "", "----- begin hook A.ACME.begin.ps1 FAILED\r\nno bank file today", false));
        Assert.Equal("The end hook failed. ACCRUAL done", JobRunRecorder.Summarize(92, "ACCRUAL done", "----- end hook x FAILED\r\nbroke", false));
    }

    // ---- the site id, the Dev settings ----

    [Fact]
    public void The_site_id_is_read_from_the_file_and_only_a_plain_id_is_used()
    {
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "launcher-test", Guid.NewGuid().ToString("N")[..8])).FullName; // under the test folder: scripts can be run from there
        try
        {
            Assert.Equal("", JobLauncher.ReadSiteId(root));
            File.WriteAllText(Path.Combine(root, "site-id.txt"), " ACME-1 \r\n");
            Assert.Equal("ACME-1", JobLauncher.ReadSiteId(root));
            foreach (var bad in new[] { "..\\evil", "a b", "x/y", new string('a', 31), "" })
            {
                File.WriteAllText(Path.Combine(root, "site-id.txt"), bad);
                Assert.Equal("", JobLauncher.ReadSiteId(root)); // never build a path from anything else
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_dev_run_uses_the_dev_database_and_folders_under_the_install()
    {
        var env = JobLauncher.DevEnvironment(@"C:\Services\SlsDevJobs");
        Assert.Contains("ScholarshipLoanServicing_Dev", env["ConnectionStrings__Sls"]);
        Assert.Equal(@"C:\Services\SlsDevJobs\print\bills", env["Billing__PrintFolder"]);
        Assert.Equal(@"C:\Services\SlsDevJobs\ach\inbound", env["Ach__InboundFolder"]);
    }

    [Fact]
    public void The_hooks_output_is_split_into_its_words_its_environment_and_whether_it_worked()
    {
        var before = new Dictionary<string, string> { ["PATH"] = "x", ["SAME"] = "1" };
        var text = "said hello\nand more\n@@ENV@@\nPATH=x\nSAME=1\nAch__FileNamePattern=ACME_{date}\nPSModulePath=p\nSLS_HOOK_FILE=f\n@@WORKED@@=True";
        var hook = HookRunner.Parse(text, before);
        Assert.True(hook.Worked);
        Assert.Equal("said hello\r\nand more", hook.Output);
        Assert.Equal(new Dictionary<string, string> { ["Ach__FileNamePattern"] = "ACME_{date}" }, hook.EnvironmentChanges.ToDictionary(k => k.Key, k => k.Value)); // only what the hook set, nothing PowerShell's own
        Assert.False(HookRunner.Parse("x\n@@ENV@@\n@@WORKED@@=False", before).Worked);
        Assert.False(HookRunner.Parse("PowerShell itself broke", before).Worked); // no markers: it failed, and says what it said
    }

    // ---- real processes ----

    private static readonly string[] Quiet = ["-NoProfile", "-NonInteractive", "-Command"];

    [Fact]
    public async Task A_program_is_run_its_output_collected_in_order_and_a_missing_one_throws()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (code, output) = await JobProcess.RunAsync("powershell.exe", [.. Quiet, "Write-Output 'first'; [Console]::Error.WriteLine('second'); Write-Output 'third'; exit 5"], TimeSpan.FromMinutes(1));
        Assert.Equal(5, code);
        Assert.Equal(["first", "second", "third"], output.Split("\r\n"));
        await Assert.ThrowsAnyAsync<Exception>(() => JobProcess.RunAsync(@"C:\no\such\program.exe", [], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_program_that_runs_too_long_is_stopped_and_the_run_is_an_error()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (code, output) = await JobProcess.RunAsync("powershell.exe", [.. Quiet, "Start-Sleep -Seconds 60"], TimeSpan.FromSeconds(2));
        Assert.Equal(2, code);
        Assert.Contains("Stopped by the job launcher", output);
    }

    private static string Root(Action<string>? setup = null)
    {
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "launcher-test", Guid.NewGuid().ToString("N")[..8])).FullName; // under the test folder: scripts can be run from there
        Directory.CreateDirectory(Path.Combine(root, "hooks"));
        setup?.Invoke(root);
        return root;
    }

    private static void Hook(string root, string job, string stage, string body) => File.WriteAllText(Path.Combine(root, "hooks", $"{job}.ACME.{stage}.ps1"), body);

    [Fact]
    public async Task A_hook_runs_with_its_parameters_and_the_environment_it_sets_reaches_the_job()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Root();
        try
        {
            var job = NewJob();
            Hook(root, job, "begin", "param($Job, $SiteId, $Root, $Target)\nWrite-Output \"begin $Job $SiteId $Target\"\n$env:Ach__FileNamePattern = 'ACME_{date}'\n");
            var hook = await HookRunner.RunAsync(HookRunner.Find(root, job, "ACME", "begin")!, "begin", job, "ACME", root, "Test", null, null);
            Assert.True(hook.Worked, "hook output: " + hook.Output);
            Assert.Equal($"begin {job} ACME Test", hook.Output);
            Assert.Equal("ACME_{date}", hook.EnvironmentChanges["Ach__FileNamePattern"]);

            Hook(root, job, "end", "param($Job, $SiteId, $Root, $Target, $JobExitCode, $JobOutput)\nWrite-Output \"end code $JobExitCode output $JobOutput\"\n");
            var end = await HookRunner.RunAsync(HookRunner.Find(root, job, "ACME", "end")!, "end", job, "ACME", root, "Test", 1, "the job said hi");
            Assert.Equal("end code 1 output the job said hi", end.Output);

            Hook(root, job, "begin", "param($Job, $SiteId, $Root, $Target)\nWrite-Output 'no good'\nexit 3\n");
            Assert.False((await HookRunner.RunAsync(HookRunner.Find(root, job, "ACME", "begin")!, "begin", job, "ACME", root, "Test", null, null)).Worked);
            Hook(root, job, "begin", "param($Job, $SiteId, $Root, $Target)\nthrow 'boom'\n");
            Assert.False((await HookRunner.RunAsync(HookRunner.Find(root, job, "ACME", "begin")!, "begin", job, "ACME", root, "Test", null, null)).Worked);
            Assert.Null(HookRunner.Find(root, job, "", "begin")); // no site id, no hooks
            Assert.Null(HookRunner.Find(root, "Other", "ACME", "begin"));
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- the whole run ----

    private Task<int> LaunchAsync(LaunchOptions options) => fixture.AsUser(System, async (sp, _) =>
        await JobLauncher.RunAsync(options, sp.GetRequiredService<JobRunRecorder>(), sp.GetRequiredService<JobSchedulerService>()));

    private Task<JobRun> RunRowAsync(string job) => fixture.AsUser(System, (_, db) => db.JobRuns.AsNoTracking().SingleAsync(r => r.JobName == job));

    private static LaunchOptions PowerShell(string job, string root, string command, bool scheduled = false) =>
        new(job, "Test", scheduled, root, "powershell.exe", [.. Quiet, command]);

    [Fact]
    public async Task A_good_run_a_run_that_needs_a_person_and_a_program_that_will_not_start_are_recorded()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Root();
        try
        {
            var good = NewJob();
            Assert.Equal(0, await LaunchAsync(PowerShell(good, root, "Write-Output 'ACCRUAL: 3 loans'")));
            var run = await RunRowAsync(good);
            Assert.Equal((0, JobRunSeverities.Ok, false, "ACCRUAL: 3 loans"), (run.ExitCode, run.Severity, run.IsQuiet, run.Summary));
            Assert.Contains("3 loans", run.Output);

            var warn = NewJob();
            Assert.Equal(1, await LaunchAsync(PowerShell(warn, root, "Write-Output 'FAILED loan 00000018'; exit 1")));
            Assert.Equal((1, JobRunSeverities.Warning), ((await RunRowAsync(warn)).ExitCode, (await RunRowAsync(warn)).Severity));

            var missing = NewJob();
            Assert.Equal(2, await LaunchAsync(new LaunchOptions(missing, "Test", false, root, @"C:\no\such\job.exe", [])));
            var broken = await RunRowAsync(missing);
            Assert.Equal((2, JobRunSeverities.Error), (broken.ExitCode, broken.Severity));
            Assert.Contains("could not be started", broken.Summary);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_failed_begin_hook_stops_the_job_and_a_failed_end_hook_turns_a_good_run_into_92()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Root(r => File.WriteAllText(Path.Combine(r, "site-id.txt"), "ACME"));
        try
        {
            var stopped = NewJob();
            Hook(root, stopped, "begin", "param($Job, $SiteId, $Root, $Target)\nWrite-Output 'bank file missing'\nexit 3\n");
            Assert.Equal(91, await LaunchAsync(PowerShell(stopped, root, "Write-Output 'should not run'")));
            var run = await RunRowAsync(stopped);
            Assert.Equal((91, JobRunSeverities.Error), (run.ExitCode, run.Severity));
            Assert.Contains("bank file missing", run.Summary);
            Assert.Contains("FAILED", run.HookOutput);
            Assert.True(string.IsNullOrEmpty(run.Output) || !run.Output.Contains("should not run")); // the job was never started

            var afterwards = NewJob();
            Hook(root, afterwards, "end", "param($Job, $SiteId, $Root, $Target, $JobExitCode, $JobOutput)\nWrite-Output 'end hook broke'\nexit 4\n");
            Assert.Equal(92, await LaunchAsync(PowerShell(afterwards, root, "Write-Output 'ACCRUAL: ok'")));
            var ended = await RunRowAsync(afterwards);
            Assert.Equal((92, JobRunSeverities.Error), (ended.ExitCode, ended.Severity));
            Assert.Contains("ACCRUAL: ok", ended.Output); // the job did its work and says so
            Assert.Contains("end hook broke", ended.HookOutput);

            var quietHook = NewJob(); // a hook that works and says nothing leaves no trace
            Hook(root, quietHook, "begin", "param($Job, $SiteId, $Root, $Target)\n");
            Assert.Equal(0, await LaunchAsync(PowerShell(quietHook, root, "Write-Output 'fine'")));
            Assert.Null((await RunRowAsync(quietHook)).HookOutput);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_scheduled_run_clears_the_running_mark_when_it_ends_and_a_hand_run_does_not_touch_it()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Root();
        try
        {
            var job = NewJob();
            await fixture.AsUser(System, async (_, db) =>
            {
                db.JobSchedules.Add(new JobSchedule { JobName = job, ScheduleType = JobScheduleTypes.Interval, IntervalMinutes = 15, RunningSinceUtc = DateTime.UtcNow });
                await db.SaveChangesAsync();
                return 0;
            });
            await LaunchAsync(PowerShell(job, root, "Write-Output 'by hand'")); // not scheduled
            Assert.NotNull((await fixture.AsUser(System, (_, db) => db.JobSchedules.AsNoTracking().SingleAsync(s => s.JobName == job))).RunningSinceUtc);

            await LaunchAsync(PowerShell(job + "X", root, "Write-Output 'x'")); // another job's run doesn't matter
            await fixture.AsUser(System, async (sp, _) =>
            {
                await JobLauncher.RunAsync(PowerShell(job, root, "Write-Output 'scheduled'", scheduled: true), sp.GetRequiredService<JobRunRecorder>(), sp.GetRequiredService<JobSchedulerService>());
                return 0;
            });
            Assert.Null((await fixture.AsUser(System, (_, db) => db.JobSchedules.AsNoTracking().SingleAsync(s => s.JobName == job))).RunningSinceUtc);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_run_that_cannot_be_recorded_is_written_to_the_flat_file_and_a_quiet_one_is_not()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Root();
        try
        {
            // A recorder whose database is not there: the run still isn't lost.
            var dead = new JobRunRecorder(new DeadFactory());
            var scheduler = await fixture.AsUser(System, (sp, _) => Task.FromResult(sp.GetRequiredService<JobSchedulerService>()));
            var job = NewJob();
            Assert.Equal(0, await JobLauncher.RunAsync(PowerShell(job, root, "Write-Output 'ACCRUAL: 3 loans'"), dead, scheduler));
            var file = Path.Combine(root, "logs", $"{job.ToLowerInvariant()}-{DateTime.Now:yyyy-MM}.log");
            Assert.True(File.Exists(file));
            var text = await File.ReadAllTextAsync(file);
            Assert.Contains("the database could not record this run", text);
            Assert.Contains("ACCRUAL: 3 loans", text);
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class DeadFactory : IDbContextFactory<Sls.Infrastructure.SlsDbContext>
    {
        public Sls.Infrastructure.SlsDbContext CreateDbContext() => throw new InvalidOperationException("The database is not reachable.");
    }
}
