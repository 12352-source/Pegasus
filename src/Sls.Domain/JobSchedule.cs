namespace Sls.Domain;

public static class JobScheduleTypes
{
    public const string Daily = "DAILY", Interval = "INTERVAL";
    public static readonly string[] All = [Daily, Interval];
}

/// <summary>
/// When one job runs, and whether it is on (R-132 – R-136, docs/02 "JobSchedule and the heartbeat"). The one-minute heartbeat reads these rows and starts the jobs that are due.
/// </summary>
public class JobSchedule : AuditableEntity
{
    public string JobName { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public string ScheduleType { get; set; } = JobScheduleTypes.Daily;
    /// <summary>For a daily job: the time of day in the business time zone.</summary>
    public TimeOnly? TimeOfDay { get; set; }
    /// <summary>For an interval job: every this many minutes, counted from midnight in the business time zone.</summary>
    public int? IntervalMinutes { get; set; }
    /// <summary>When the heartbeat will next start it. Empty: the heartbeat works it out.</summary>
    public DateTime? NextDueUtc { get; set; }
    /// <summary>Set when a run is claimed, cleared when the launcher finishes. A mark older than <see cref="JobScheduleRules.StaleRunning"/> is ignored.</summary>
    public DateTime? RunningSinceUtc { get; set; }
    public DateTime? LastStartedAtUtc { get; set; }
    /// <summary>"Run now": the next heartbeat starts the job and clears these two.</summary>
    public DateTime? RunRequestedAtUtc { get; set; }
    public int? RunRequestedByUserId { get; set; }
}

/// <summary>One row: when the heartbeat last ticked (R-137). Written by a direct update every minute, so it is not in the change history.</summary>
[NotAudited]
public class JobSchedulerStatus : AuditableEntity
{
    public int Id { get; set; } = 1;
    public DateTime? LastTickAtUtc { get; set; }
    public string? LastTickMachine { get; set; }
}

/// <summary>A job's standard schedule, what it does, and where it comes in the nightly order.</summary>
public sealed record JobDefault(string JobName, string Description, string ScheduleType, TimeOnly? TimeOfDay, int? IntervalMinutes, int? NightlyOrder, string IfOff);

public static class JobScheduleRules
{
    /// <summary>The schedule a job gets when it has no row yet. The nightly order is the order the jobs depend on each other (docs/02).</summary>
    public static readonly IReadOnlyList<JobDefault> Defaults =
    [
        new("Accrual", "Charges every active loan's daily interest through yesterday.", JobScheduleTypes.Daily, new(0, 15), null, 1, "Interest is not being charged."),
        new("Delinquency", "Brings days and amounts past due up to date and charges late fees, emails and letters.", JobScheduleTypes.Daily, new(0, 45), null, 2, "Late fees and the late schedule are not running."),
        new("Deferment", "Makes the repayment terms for deferred loans and starts repayment when a deferment ends.", JobScheduleTypes.Daily, new(0, 50), null, 3, "Deferments are not being worked."),
        new("Forgiveness", "Posts the forgiveness batches that people have submitted.", JobScheduleTypes.Daily, new(0, 55), null, 4, "Submitted forgiveness batches are not being posted."),
        new("Billing", "Makes the monthly bills due today.", JobScheduleTypes.Daily, new(1, 0), null, 5, "Bills are not being made."),
        new("Ach", "Posts ACH debits whose day has come and builds the next ACH debit file.", JobScheduleTypes.Daily, new(1, 20), null, 6, "ACH debits are not being posted or sent."),
        new("Letters", "Makes the repayment disclosures that are waiting.", JobScheduleTypes.Daily, new(1, 30), null, 7, "Repayment disclosures are not being made."),
        new("EndOfDay", "Once a business day has ended, snapshots balances and runs the cash / non-cash check.", JobScheduleTypes.Interval, null, 15, null, "The end of day check is not running."),
        new("AchReturns", "Loads the bank's return and notification files from the inbound folder.", JobScheduleTypes.Interval, null, 15, null, "Bank return files are not being loaded."),
    ];

    public static JobDefault? DefaultFor(string job) => Defaults.FirstOrDefault(d => d.JobName == job);

    public const int MinIntervalMinutes = 5, MaxIntervalMinutes = 1440;

    /// <summary>A job due more than this long ago is skipped, not run at the wrong time of day (R-136).</summary>
    public static readonly TimeSpan MaxLate = TimeSpan.FromHours(4);

    /// <summary>A "running" mark older than this is from a launcher that died, and is ignored. The launcher stops a job after 2 hours.</summary>
    public static readonly TimeSpan StaleRunning = TimeSpan.FromHours(3);

    /// <summary>The heartbeat is stopped when it has not ticked for this long (R-137).</summary>
    public static readonly TimeSpan HeartbeatStopped = TimeSpan.FromMinutes(10);

    /// <summary>The problem with a schedule as typed, or null when it is fine.</summary>
    public static string? Problem(string scheduleType, TimeOnly? timeOfDay, int? intervalMinutes) => scheduleType switch
    {
        JobScheduleTypes.Daily => timeOfDay is null ? "Enter the time of day."
            : intervalMinutes is not null ? "A daily job has a time of day, not an interval."
            : null,
        JobScheduleTypes.Interval => intervalMinutes is null ? "Enter how many minutes between runs."
            : intervalMinutes is < MinIntervalMinutes or > MaxIntervalMinutes ? $"Minutes between runs must be from {MinIntervalMinutes} to {MaxIntervalMinutes}."
            : timeOfDay is not null ? "An interval job has minutes between runs, not a time of day."
            : null,
        _ => "Choose daily or every so many minutes.",
    };

    /// <summary>
    /// The next moment after <paramref name="afterUtc"/> the job is due (R-134). A daily time that doesn't exist on the day the clocks go forward runs at the first moment after the gap;
    /// one that happens twice runs at its first occurrence. Interval slots are counted from local midnight, and the count starts again each midnight.
    /// </summary>
    public static DateTime NextDueUtc(string scheduleType, TimeOnly? timeOfDay, int? intervalMinutes, DateTime afterUtc, TimeZoneInfo zone)
    {
        afterUtc = DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(afterUtc, zone);
        var today = local.Date;
        if (scheduleType == JobScheduleTypes.Daily)
        {
            var time = timeOfDay ?? throw new ArgumentException("A daily job needs a time of day.");
            for (var day = 0; day < 4; day++)
            {
                var candidate = LocalToUtc(today.AddDays(day) + time.ToTimeSpan(), zone);
                if (candidate > afterUtc) return candidate;
            }
            throw new InvalidOperationException("No next time found for a daily job.");
        }

        var step = intervalMinutes ?? throw new ArgumentException("An interval job needs minutes between runs.");
        if (step < 1) throw new ArgumentException("The interval must be at least a minute.");
        for (var dayOffset = 0; dayOffset < 3; dayOffset++)
        {
            var midnight = today.AddDays(dayOffset);
            for (var minute = 0; minute < 1440; minute += step)
            {
                var candidate = LocalToUtc(midnight.AddMinutes(minute), zone);
                if (candidate > afterUtc) return candidate;
            }
        }
        throw new InvalidOperationException("No next time found for an interval job.");
    }

    private static DateTime LocalToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var i = 0; i < 180 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(1); // the clocks went forward: the first moment after the gap
        if (zone.IsAmbiguousTime(local)) return DateTime.SpecifyKind(local - zone.GetAmbiguousTimeOffsets(local).Max(), DateTimeKind.Utc); // the clocks went back: the first time
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>
    /// What to warn about, without blocking (R-136): a nightly job out of its order (it should come after the one it depends on), and a nightly job that is off or not daily.
    /// Only jobs that are on, and daily, are compared.
    /// </summary>
    public static List<string> Warnings(IEnumerable<JobSchedule> schedules)
    {
        var byJob = schedules.ToDictionary(s => s.JobName);
        var warnings = new List<string>();
        var nightly = Defaults.Where(d => d.NightlyOrder is not null).OrderBy(d => d.NightlyOrder).ToList();
        foreach (var d in nightly)
        {
            if (!byJob.TryGetValue(d.JobName, out var s)) continue;
            if (!s.IsEnabled) warnings.Add($"{d.JobName} is off. {d.IfOff}");
            else if (s.ScheduleType != JobScheduleTypes.Daily) warnings.Add($"{d.JobName} is not a daily job, but the nightly jobs depend on each other's order.");
        }
        var daily = nightly.Select(d => byJob.GetValueOrDefault(d.JobName)).Where(s => s is { IsEnabled: true, ScheduleType: JobScheduleTypes.Daily, TimeOfDay: not null }).Select(s => s!).ToList();
        for (var i = 1; i < daily.Count; i++)
            for (var j = 0; j < i; j++)
                if (daily[i].TimeOfDay!.Value <= daily[j].TimeOfDay!.Value)
                    warnings.Add($"{daily[i].JobName} ({Show(daily[i].TimeOfDay)}) should run after {daily[j].JobName} ({Show(daily[j].TimeOfDay)}).");
        return warnings;
    }

    public static string Show(TimeOnly? time) => time is { } t ? t.ToString("HH:mm") : "";

    /// <summary>"Daily at 00:15" or "Every 15 minutes".</summary>
    public static string When(JobSchedule s) => s.ScheduleType == JobScheduleTypes.Daily ? $"Daily at {Show(s.TimeOfDay)}" : $"Every {s.IntervalMinutes} minutes";
}
