using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Sls.Application.JobRuns;

namespace Sls.Jobs.Run;

/// <param name="Program">Run this program instead of the job's own (for tests).</param>
/// <param name="Nexus">NexusOrchestrator started this run (R-149): the run is claimed against an overlapping one, and a Warning (exit 1) is reported to Nexus as 0, because Nexus counts every other code as a failure.</param>
public sealed record LaunchOptions(string Job, string Target, bool Scheduled, string Root, string? Program = null, IReadOnlyList<string>? ProgramArgs = null, bool Nexus = false);

/// <summary>
/// Starts one job, doing what deploy\run-job.ps1 did (R-138): the site hooks, the job program, the run record, and the exit codes (91 the begin hook failed, 92 the end hook failed, 2 the program
/// could not be started or was stopped after two hours). It is the one entry point for a job here and in the cloud.
/// </summary>
public static partial class JobLauncher
{
    public static readonly TimeSpan JobLimit = TimeSpan.FromHours(2);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,30}$")]
    private static partial Regex PlainSiteId();

    /// <summary>The site id from <c>site-id.txt</c>, or empty (never anything but a plain id: it is used to build a path).</summary>
    public static string ReadSiteId(string root)
    {
        var file = Path.Combine(root, "site-id.txt");
        if (!File.Exists(file)) return "";
        var id = File.ReadAllText(file).Trim();
        return PlainSiteId().IsMatch(id) ? id : "";
    }

    /// <summary>The settings a Dev run needs, so the same programs serve the Dev database and the print and ACH folders under this install (as run-job.ps1 -Target Dev did).</summary>
    public static Dictionary<string, string> DevEnvironment(string root) => new()
    {
        ["ConnectionStrings__Sls"] = "Server=localhost;Database=ScholarshipLoanServicing_Dev;Integrated Security=True;TrustServerCertificate=True;",
        ["Billing__PrintFolder"] = Path.Combine(root, "print", "bills"),
        ["Letters__PrintFolder"] = Path.Combine(root, "print", "letters"),
        ["Ach__OutboundFolder"] = Path.Combine(root, "ach", "outbound"),
        ["Ach__InboundFolder"] = Path.Combine(root, "ach", "inbound"),
    };

    /// <summary>The thumbprint of the shared key ring certificate in the machine store (the one the site uses), or null (Windows only).</summary>
    public static string? FindKeyRingThumbprint()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Where(c => c.Subject == "CN=Scholarship Loan Servicing key ring" && c.HasPrivateKey).OrderByDescending(c => c.NotAfter).FirstOrDefault()?.Thumbprint;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Where the job program is: <c>&lt;root&gt;\&lt;Job&gt;\Sls.Jobs.&lt;Job&gt;.exe</c> (without .exe on a machine that doesn't use it).</summary>
    public static string JobProgram(string root, string job)
    {
        var exe = Path.Combine(root, job, $"Sls.Jobs.{job}.exe");
        return File.Exists(exe) || OperatingSystem.IsWindows() ? exe : Path.Combine(root, job, $"Sls.Jobs.{job}");
    }

    /// <summary>Runs the job and records it. Returns the exit code the launcher should exit with.</summary>
    public static async Task<int> RunAsync(LaunchOptions options, JobRunRecorder recorder, JobSchedulerService scheduler, CancellationToken ct = default)
    {
        var started = DateTime.UtcNow;
        var siteId = ReadSiteId(options.Root);
        var machine = Environment.MachineName;
        var hookLog = new List<string>();
        var jobEnvironment = new Dictionary<string, string>();
        var exitCode = 0;
        var output = "";
        if (options.Nexus && !await scheduler.TryMarkStartedAsync(options.Job, null, ct))
        {
            Console.WriteLine($"{options.Job} is still running from an earlier start, so this start was skipped.");
            return 0; // a skipped slot is not a failure (R-136)
        }
        try
        {
            // Begin hook: one that fails stops the job (91).
            if (HookRunner.Find(options.Root, options.Job, siteId, "begin") is { } begin && OperatingSystem.IsWindows())
            {
                var hook = await HookRunner.RunAsync(begin, "begin", options.Job, siteId, options.Root, options.Target, null, null, ct);
                Log(hookLog, "begin", begin, hook);
                foreach (var (name, value) in hook.EnvironmentChanges) jobEnvironment[name] = value;
                if (!hook.Worked) return exitCode = await FinishAsync(91, "", started, options, siteId, machine, hookLog, recorder, ct);
            }

            // The job program. If it can't even be started, that is an Error run with the reason, never a silent 0.
            try
            {
                (exitCode, output) = await JobProcess.RunAsync(options.Program ?? JobProgram(options.Root, options.Job), options.ProgramArgs ?? ["--environment", "Test"], JobLimit, jobEnvironment, options.Root, true, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                (exitCode, output) = (2, $"The {options.Job} job program could not be started: {ex.Message}");
            }

            // End hook: one that fails turns a good run into 92; the job is never run again because of it.
            if (HookRunner.Find(options.Root, options.Job, siteId, "end") is { } end && OperatingSystem.IsWindows())
            {
                var hook = await HookRunner.RunAsync(end, "end", options.Job, siteId, options.Root, options.Target, exitCode, output, ct);
                Log(hookLog, "end", end, hook);
                if (exitCode == 0 && !hook.Worked) exitCode = 92;
            }
            return await FinishAsync(exitCode, output, started, options, siteId, machine, hookLog, recorder, ct);
        }
        finally
        {
            // A scheduled start was claimed by the heartbeat: let the next slot start now this run is over.
            if (options.Scheduled || options.Nexus)
            {
                try { await scheduler.MarkFinishedAsync(options.Job, CancellationToken.None); }
                catch (Exception) { /* the stale mark is ignored after three hours anyway */ }
            }
        }
    }

    // A hook that worked and said nothing leaves no trace (the returns job runs every 15 minutes and usually has nothing to do).
    private static void Log(List<string> hookLog, string stage, string file, HookResult hook)
    {
        if (hook.Worked && string.IsNullOrWhiteSpace(hook.Output)) return;
        hookLog.Add($"----- {stage} hook {Path.GetFileName(file)} {(hook.Worked ? "output" : "FAILED")}");
        if (!string.IsNullOrWhiteSpace(hook.Output)) hookLog.Add(hook.Output);
    }

    private static async Task<int> FinishAsync(int exitCode, string output, DateTime started, LaunchOptions options, string siteId, string machine, List<string> hookLog,
        JobRunRecorder recorder, CancellationToken ct)
    {
        var hookText = string.Join("\r\n", hookLog);
        var quiet = JobRunRecorder.IsQuiet(options.Job, exitCode, output, hookLog.Count > 0);
        var report = new JobRunReport(options.Job, options.Target, siteId, machine, started, DateTime.UtcNow, exitCode, quiet, JobRunRecorder.Summarize(exitCode, output, hookText, quiet),
            output, hookText);
        try
        {
            await recorder.RecordAsync(report, ct);
        }
        catch (Exception ex) when (!quiet)
        {
            WriteFlatFile(options, report, ex.Message); // the database could not record it: the old flat file, so the run is not lost
        }
        catch (Exception) { /* a quiet run that can't be recorded is not worth a file */ }
        return options.Nexus && exitCode == 1 ? 0 : exitCode; // Nexus treats any non-zero code as a failure; the Warning is in Pegasus's own run log
    }

    private static void WriteFlatFile(LaunchOptions options, JobRunReport report, string why)
    {
        try
        {
            var logs = Path.Combine(options.Root, "logs");
            Directory.CreateDirectory(logs);
            var text = $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} (exit code {report.ExitCode}; the database could not record this run: {why})\r\n"
                + (string.IsNullOrEmpty(report.Output) ? "" : report.Output + "\r\n") + (string.IsNullOrEmpty(report.HookOutput) ? "" : report.HookOutput + "\r\n");
            File.AppendAllText(Path.Combine(logs, $"{options.Job.ToLowerInvariant()}-{DateTime.Now:yyyy-MM}.log"), text);
        }
        catch (Exception) { /* nowhere left to write */ }
    }
}
