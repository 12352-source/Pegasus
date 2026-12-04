using System.Net;

namespace Sls.Application.Security;

/// <summary>
/// The staff IP range (R-145, decided 2026-12-04): the addresses the staff website may be reached from. A setting lists networks written as
/// <c>10.1.0.0/16</c> or single addresses, separated by commas, semicolons or spaces. An empty list means no restriction. This computer itself
/// (loopback) is always allowed, so someone sitting at the server can still get in.
/// </summary>
public sealed class StaffIpRanges
{
    private readonly List<IPNetwork> _networks;

    private StaffIpRanges(List<IPNetwork> networks) => _networks = networks;

    /// <summary>True when no range is set, so every address is allowed.</summary>
    public bool IsOpen => _networks.Count == 0;

    public IReadOnlyList<IPNetwork> Networks => _networks;

    /// <summary>Reads the setting's text. A bad entry throws, so a typo stops the site starting with a clear message rather than silently locking staff out or letting everyone in.</summary>
    public static StaffIpRanges Parse(string? setting)
    {
        var networks = new List<IPNetwork>();
        foreach (var part in (setting ?? "").Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (IPNetwork.TryParse(part, out var network)) networks.Add(network);
            else if (IPAddress.TryParse(part, out var single)) networks.Add(new IPNetwork(single, single.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128));
            else throw new FormatException($"'{part}' isn't an IP address or a network like 10.1.0.0/16 (setting Security:StaffIpRanges).");
        }
        return new StaffIpRanges(networks);
    }

    public bool Allows(IPAddress? address)
    {
        if (IsOpen) return true;
        if (address is null) return false; // no address known: not provably inside the range
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        return _networks.Any(n => n.Contains(address));
    }
}
