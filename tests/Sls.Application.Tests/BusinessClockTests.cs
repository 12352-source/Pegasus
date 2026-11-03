using Sls.Application.Servicing;

namespace Sls.Application.Tests;

public class BusinessClockTests
{
    /// <summary>The fallback for older Windows (helmsdev02) must be the very same zone, daylight saving included.</summary>
    [Fact]
    public void Each_windows_name_keeps_the_same_time_as_its_international_name()
    {
        DateTimeOffset[] moments = [new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero), new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero), new(2026, 11, 1, 7, 30, 0, TimeSpan.Zero)];
        foreach (var (international, windows) in BusinessClock.WindowsNames)
        {
            var expected = TimeZoneInfo.FindSystemTimeZoneById(international);
            var fallback = TimeZoneInfo.FindSystemTimeZoneById(windows);
            foreach (var moment in moments)
                Assert.Equal(expected.GetUtcOffset(moment), fallback.GetUtcOffset(moment));
        }
    }

    [Fact]
    public void The_default_zone_is_found()
    {
        Assert.Equal(TimeSpan.FromHours(-6), BusinessClock.FindZone(BusinessClock.DefaultTimeZone).GetUtcOffset(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero)));
    }
}
