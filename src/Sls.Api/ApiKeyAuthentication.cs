using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Sls.Application.LoanLoad;
using Sls.Infrastructure;

namespace Sls.Api;

/// <summary>
/// Signs in a calling system by the key in its X-Api-Key header (docs/04-loan-load-api.md, Q-21).
/// A missing, unknown or switched-off key gets 401. The key itself is never logged.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ApiClientService clients)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string ClientIdClaim = "sls_api_client_id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeys.HeaderName, out var values)) return AuthenticateResult.NoResult();

        var client = await clients.AuthenticateAsync(values.ToString(), Context.RequestAborted);
        if (client is null)
        {
            Logger.LogWarning("Refused an API call with an unknown or switched-off key from {RemoteIp}", Context.Connection.RemoteIpAddress);
            return AuthenticateResult.Fail("Unknown or inactive API key.");
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, client.Name), new Claim(ClientIdClaim, client.ApiClientId.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
