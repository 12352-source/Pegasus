using Microsoft.AspNetCore.HttpOverrides;
using Sls.Application.Security;

namespace Sls.Web.Security;

/// <summary>
/// The staff IP range for the website (R-145, decided 2026-12-04; docs/03, docs/12): when <c>Security:StaffIpRanges</c> lists networks, a request from any other
/// address gets a plain 403 before sign-in, pages, the live connection or any file is served. Behind a load balancer the caller's address arrives in
/// <c>X-Forwarded-For</c>; it is believed only when the request comes from a proxy listed in <c>Security:TrustedProxies</c>. The API for the originating
/// system is a different program and isn't covered.
/// </summary>
public static class StaffIpGuard
{
    public const string RangesSetting = "Security:StaffIpRanges", ProxiesSetting = "Security:TrustedProxies";

    public static void UseStaffIpRange(this WebApplication app)
    {
        var ranges = StaffIpRanges.Parse(app.Configuration[RangesSetting]);
        var proxies = ParseProxies(app.Configuration[ProxiesSetting]);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Sls.Web.StaffIpGuard");

        if (proxies.Count > 0)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
            forwarded.KnownProxies.Clear();
            forwarded.KnownNetworks.Clear();
            foreach (var network in proxies) forwarded.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(network.BaseAddress, network.PrefixLength));
            app.UseForwardedHeaders(forwarded);
        }
        if (ranges.IsOpen) return;

        logger.LogInformation("Staff IP range is on: {Count} network(s). Other addresses get 403.", ranges.Networks.Count);
        app.Use(async (context, next) =>
        {
            var address = context.Connection.RemoteIpAddress;
            if (ranges.Allows(address)) { await next(); return; }
            logger.LogWarning("Refused {Path} from {Address}: outside the staff IP range.", context.Request.Path.Value, address);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync($"Pegasus can only be used from the staff network. Your address is {address?.ToString() ?? "unknown"}.");
        });
    }

    // The same text format as the staff range; a single address is one proxy.
    private static List<System.Net.IPNetwork> ParseProxies(string? setting) => [.. StaffIpRanges.Parse(setting).Networks];
}
