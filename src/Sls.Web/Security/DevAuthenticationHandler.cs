using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Sls.Web.Security;

public sealed class DevAuthenticationOptions : AuthenticationSchemeOptions
{
    public string Login { get; set; } = "";
}

/// <summary>
/// Development only: signs every request in as <see cref="DevAuthenticationOptions.Login"/>
/// (your Windows account by default) so the site can be worked on before the Entra ID app
/// registration exists. Startup refuses to use it outside the Development environment.
/// </summary>
public sealed class DevAuthenticationHandler(
    IOptionsMonitor<DevAuthenticationOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<DevAuthenticationOptions>(options, logger, encoder)
{
    public const string SchemeName = "Development";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, Options.Login)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.Redirect("/access-denied");
        return Task.CompletedTask;
    }
}
