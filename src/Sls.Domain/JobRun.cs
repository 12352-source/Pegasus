namespace Sls.Domain;

/// <summary>The result of one run of a scheduled job (R-127): what the status light and the Job Runs page show.</summary>
public static class JobRunSeverities
{
    public const string Ok = "OK", Warning = "WARNING", Error = "ERROR";
    public static readonly string[] All = [Ok, Warning, Error];

    /// <summary>Exit code 0 is OK, 1 means the job worked but something needs a person (Warning), anything else is an Error (bad setup, a failed hook, a crash).</summary>
    public static string FromExitCode(int exitCode) => exitCode switch { 0 => Ok, 1 => Warning, _ => Error };

    public static string Label(string severity) => severity switch { Ok => "OK", Warning => "Warning", Error => "Error", _ => severity };
}

/// <summary>The scheduled jobs, and how long each may go without a run before the status light says it is late (R-131).</summary>
public static class JobRunRules
{
    public static readonly string[] Jobs = ["Accrual", "Delinquency", "Deferment", "EndOfDay", "Billing", "Ach", "AchReturns", "Letters", "Forgiveness"];

    /// <summary>The 15-minute jobs may go an hour; the nightly ones 26 hours (a daily run, and two hours of slack).</summary>
    public static TimeSpan MaxGap(string job) => job is "EndOfDay" or "AchReturns" ? TimeSpan.FromHours(1) : TimeSpan.FromHours(26);

    /// <summary>How long a run that found nothing to do is kept (R-128).</summary>
    public static readonly TimeSpan QuietRunsKept = TimeSpan.FromDays(7);

    /// <summary>How long every other run is kept: 13 months (R-128).</summary>
    public static readonly TimeSpan RunsKept = TimeSpan.FromDays(396);

    /// <summary>Output is cut at this many characters, with a note (the wrapper does the cutting).</summary>
    public const int MaxOutputLength = 500_000;
}

/// <summary>
/// One scheduled run of a job (R-126, docs/02-data-model.md "JobRun"). Written by deploy\run-job.ps1, not by the job programs, so a run that never started (a bad option, a failed
/// begin hook) is recorded too. Holds no SSN, driver license or bank account number: the jobs never print them. Staff can only mark a Warning or Error reviewed.
/// </summary>
public class JobRun : AuditableEntity
{
    public int JobRunId { get; set; }
    public string JobName { get; set; } = "";
    /// <summary><c>Test</c> (UAT) or <c>Dev</c>.</summary>
    public string Target { get; set; } = "Test";
    public string? SiteId { get; set; }
    public string MachineName { get; set; } = "";
    public DateTime StartedAtUtc { get; set; }
    public DateTime EndedAtUtc { get; set; }
    public int ExitCode { get; set; }
    public string Severity { get; set; } = JobRunSeverities.Ok;
    /// <summary>The job had nothing to do: no output is kept, and the row is deleted after a week.</summary>
    public bool IsQuiet { get; set; }
    public string Summary { get; set; } = "";
    [NotAudited] public string? Output { get; set; }
    [NotAudited] public string? HookOutput { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public int? ReviewedByUserId { get; set; }
    public string? ReviewNote { get; set; }
}
