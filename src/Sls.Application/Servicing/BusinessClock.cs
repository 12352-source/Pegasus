using Microsoft.Extensions.Configuration;

namespace Sls.Application.Servicing;

/// <summary>
/// "Today" for the business: the date in its time zone (setting Business:TimeZone, default US Central;
/// Q-65 to confirm). Servers run on UTC, which is already tomorrow by late evening in Texas.
/// </summary>
public sealed class BusinessClock(TimeProvider clock, IConfiguration configuration)
{
    public const string DefaultTimeZone = "America/Chicago";

    private readonly TimeZoneInfo _zone = FindZone(configuration["Business:TimeZone"] ?? DefaultTimeZone);

    /// <summary>
    /// Windows names for the US zones, for Windows older than Server 2019 (helmsdev02), which doesn't know
    /// names like America/Chicago and can't translate them either.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> WindowsNames = new Dictionary<string, string>
    {
        ["America/New_York"] = "Eastern Standard Time",
        ["America/Chicago"] = "Central Standard Time",
        ["America/Denver"] = "Mountain Standard Time",
        ["America/Phoenix"] = "US Mountain Standard Time",
        ["America/Los_Angeles"] = "Pacific Standard Time",
    };

    public static TimeZoneInfo FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) when (WindowsNames.TryGetValue(id, out var windowsName))
        {
            return TimeZoneInfo.FindSystemTimeZoneById(windowsName);
        }
    }

    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>The business's local date and time now.</summary>
    public DateTime Now => TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone).DateTime;

    /// <summary>A business local time as UTC, for storing.</summary>
    public DateTime ToUtc(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (_zone.IsInvalidTime(local)) local = local.AddHours(1); // a time skipped when clocks go forward
        return TimeZoneInfo.ConvertTimeToUtc(local, _zone);
    }

    /// <summary>The time zone's id, e.g. America/Chicago, for labelling times shown to staff.</summary>
    public string ZoneId => _zone.Id;

    /// <summary>A stored UTC time as the business's local time.</summary>
    public DateTime ToBusinessTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);
}
