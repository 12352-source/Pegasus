using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Sls.Application.LoanLoad;
using Sls.Domain;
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
    /// <summary>One claim per switch the key has on (Q-101): see <see cref="ApiAccess"/>.</summary>
    public const string AccessClaim = "sls_api_access";
    private const string ClientItem = "Sls.ApiClient";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeys.HeaderName, out var values)) return AuthenticateResult.NoResult();

        var client = await clients.AuthenticateAsync(values.ToString(), Context.RequestAborted);
        if (client is null)
        {
            Logger.LogWarning("Refused an API call with an unknown or switched-off key from {RemoteIp}", Context.Connection.RemoteIpAddress);
            return AuthenticateResult.Fail("Unknown or inactive API key.");
        }

        Context.Items[ClientItem] = client;
        var claims = new List<Claim> { new(ClaimTypes.Name, client.Name), new(ClientIdClaim, client.ApiClientId.ToString()) };
        if (client.CanLoadLoans) claims.Add(new(AccessClaim, ApiAccess.LoadLoans));
        if (client.CanViewAccounts) claims.Add(new(AccessClaim, ApiAccess.ViewAccounts));
        if (client.CanUpdateContact) claims.Add(new(AccessClaim, ApiAccess.UpdateContact));
        if (client.CanUpdateAch) claims.Add(new(AccessClaim, ApiAccess.UpdateAch));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    /// <summary>The signed-in key, for the endpoints.</summary>
    public static ApiClientSummary ClientOf(HttpContext context) =>
        context.Items[ClientItem] as ApiClientSummary ?? throw new InvalidOperationException("No API key signed in.");
}

/// <summary>The switches on an API key (Q-101), as claim values and authorization policy names.</summary>
public static class ApiAccess
{
    public const string LoadLoans = "load-loans", ViewAccounts = "view-accounts", UpdateContact = "update-contact", UpdateAch = "update-ach";
    public static readonly string[] All = [LoadLoans, ViewAccounts, UpdateContact, UpdateAch];
}

/// <summary>
/// Who an API request's saves are stamped and audited as. SYSTEM unless an account-access endpoint switches it
/// to the API key's own user (Q-101). Loan loads stay SYSTEM, as before.
/// </summary>
public sealed class ApiActingUser : ICurrentUser
{
    public int UserId { get; private set; } = AppUser.SystemUserId;

    public void ActAs(int userId) => UserId = userId;
}
