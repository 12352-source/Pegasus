using System.Net;
using Sls.Application.Security;

namespace Sls.Integration.Tests;

/// <summary>The staff IP range (R-145): which addresses the staff website answers.</summary>
public class StaffIpRangesTests
{
    private static IPAddress Ip(string text) => IPAddress.Parse(text);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void No_range_means_everyone_is_allowed(string? setting)
    {
        var ranges = StaffIpRanges.Parse(setting);
        Assert.True(ranges.IsOpen);
        Assert.True(ranges.Allows(Ip("8.8.8.8")));
        Assert.True(ranges.Allows(null));
    }

    [Fact]
    public void Networks_and_single_addresses_are_matched_and_everything_else_is_refused()
    {
        var ranges = StaffIpRanges.Parse("10.1.0.0/16, 203.0.113.5; 2001:db8::/32");
        Assert.False(ranges.IsOpen);
        Assert.True(ranges.Allows(Ip("10.1.200.9")));
        Assert.True(ranges.Allows(Ip("203.0.113.5")));
        Assert.True(ranges.Allows(Ip("2001:db8:1::7")));
        Assert.False(ranges.Allows(Ip("10.2.0.1")));
        Assert.False(ranges.Allows(Ip("203.0.113.6")));
        Assert.False(ranges.Allows(Ip("2001:db9::1")));
        Assert.False(ranges.Allows(null)); // an unknown address can't be shown to be inside
    }

    [Fact]
    public void An_IPv4_address_arriving_in_IPv6_form_still_matches()
    {
        var ranges = StaffIpRanges.Parse("10.1.0.0/16");
        Assert.True(ranges.Allows(Ip("::ffff:10.1.2.3")));
        Assert.False(ranges.Allows(Ip("::ffff:11.1.2.3")));
    }

    [Fact]
    public void This_computer_is_always_allowed_so_someone_at_the_server_can_get_back_in()
    {
        var ranges = StaffIpRanges.Parse("10.1.0.0/16");
        Assert.True(ranges.Allows(IPAddress.Loopback));
        Assert.True(ranges.Allows(IPAddress.IPv6Loopback));
    }

    [Theory]
    [InlineData("10.1.0.0/99")]
    [InlineData("office")]
    [InlineData("10.1.0.0/16, banana")]
    public void A_bad_entry_stops_the_site_starting_instead_of_guessing(string setting)
    {
        var ex = Assert.Throws<FormatException>(() => StaffIpRanges.Parse(setting));
        Assert.Contains("Security:StaffIpRanges", ex.Message);
    }
}
