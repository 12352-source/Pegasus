using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.JobRuns;

/// <summary>What the launcher writes down about one run (R-126). Times are UTC.</summary>
public sealed record JobRunReport(
    string Job, string Target, string? SiteId, string Machine, DateTime StartedUtc, DateTime EndedUtc, int ExitCode, bool IsQuiet, string Summary, string? Output, string? HookOutput);

/// <summary>
/// Writes a job run to the JobRuns table (R-126, R-128) and tidies old rows. Used by the job launcher and by the heartbeat; it replaces what deploy\run-job.ps1 did itself.
/// </summary>
public class JobRunRecorder(IDbContextFactory<SlsDbContext> dbFactory)
{
    /// <summary>Jobs that usually have nothing to do: a run that finds nothing is a small row, kept a week.</summary>
    private static readonly string[] QuietJobs = ["EndOfDay", "AchReturns", "Forgiveness"];

    /// <summary>The run found nothing to do (R-128): one of the quiet jobs, exit code 0, "Nothing to do" in its output, and no hook said anything.</summary>
    public static bool IsQuiet(string job, int exitCode, string output, bool hookSaidSomething) =>
        QuietJobs.Contains(job) && exitCode == 0 && output.Contains("Nothing to do", StringComparison.Ordinal) && !hookSaidSomething;

    /// <summary>One line that says what the run did: the first line the job printed, or why there was none. For a failed hook (91, 92) the hook's words are used when the job printed nothing.</summary>
    public static string Summarize(int exitCode, string output, string hookText, bool isQuiet)
    {
        if (isQuiet) return "Nothing to do";
        var source = !string.IsNullOrWhiteSpace(output) ? output
            : string.Join("\n", hookText.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !l.StartsWith("-----", StringComparison.Ordinal)));
        var first = WithoutLogLines(source).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0)
            ?? source.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0); // only log messages: better than "printed nothing"
        var lead = exitCode switch { 91 => "The begin hook failed, so the job was not run. ", 92 => "The end hook failed. ", _ => "" };
        first ??= exitCode == 0 ? "It printed nothing." : $"Exit code {exitCode} and it printed nothing.";
        return lead + first;
    }

    private static readonly string[] LogLevels = ["trce:", "dbug:", "info:", "warn:", "fail:", "crit:"];

    /// <summary>
    /// The output's lines without .NET's own log messages (<c>warn: Microsoft.EntityFrameworkCore.Query[20504]</c> and the indented lines that follow it),
    /// so the summary is the job's own first line, not a framework message. The full output is still kept whole.
    /// </summary>
    internal static IEnumerable<string> WithoutLogLines(string output)
    {
        var inLogMessage = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (LogLevels.Any(level => line.StartsWith(level, StringComparison.Ordinal))) { inLogMessage = true; continue; }
            if (inLogMessage && line.Length > 0 && char.IsWhiteSpace(line[0])) continue; // a log message's own continuation lines are indented
            inLogMessage = false;
            yield return line;
        }
    }

    private static string? Cut(string? text, int max, string note) => text is null || text.Length <= max ? text : text[..max] + "\r\n" + note;

    /// <summary>Records the run, then deletes quiet runs older than a week and every run older than 13 months (R-128).</summary>
    public async Task RecordAsync(JobRunReport r, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var summary = r.Summary.Length <= 300 ? r.Summary : r.Summary[..297] + "...";
        db.JobRuns.Add(new JobRun
        {
            JobName = r.Job, Target = r.Target, SiteId = string.IsNullOrEmpty(r.SiteId) ? null : r.SiteId, MachineName = r.Machine.Length <= 60 ? r.Machine : r.Machine[..60],
            StartedAtUtc = r.StartedUtc, EndedAtUtc = r.EndedUtc, ExitCode = r.ExitCode, Severity = JobRunSeverities.FromExitCode(r.ExitCode), IsQuiet = r.IsQuiet, Summary = summary,
            Output = r.IsQuiet ? null : Cut(r.Output, JobRunRules.MaxOutputLength, $"[The output was cut here: it was longer than {JobRunRules.MaxOutputLength} characters.]"),
            HookOutput = string.IsNullOrWhiteSpace(r.HookOutput) ? null : Cut(r.HookOutput, JobRunRules.MaxOutputLength, "[Cut here.]"),
        });
        await db.SaveChangesAsync(ct);

        var now = DateTime.UtcNow;
        var quietBefore = now - JobRunRules.QuietRunsKept;
        var allBefore = now - JobRunRules.RunsKept;
        await db.JobRuns.Where(x => (x.IsQuiet && x.StartedAtUtc < quietBefore) || x.StartedAtUtc < allBefore).ExecuteDeleteAsync(ct);
    }
}
