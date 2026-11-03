using Microsoft.Extensions.Configuration;

namespace Sls.Application.Servicing;

/// <summary>
/// "Today" for the business: the date in its time zone (setting Business:TimeZone, default US Central;
/// Q-65 to confirm). Servers run on UTC, which is already tomorrow by late evening in Texas.
/// </summary>
public sealed class BusinessClock(TimeProvider clock, IConfiguration configuration)
{
    public const string DefaultTimeZone = "America/Chicago";

    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Business:TimeZone"] ?? DefaultTimeZone);

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone).DateTime);

    /// <summary>The time zone's id, e.g. America/Chicago, for labelling times shown to staff.</summary>
    public string ZoneId => _zone.Id;

    /// <summary>A stored UTC time as the business's local time.</summary>
    public DateTime ToBusinessTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);
}
