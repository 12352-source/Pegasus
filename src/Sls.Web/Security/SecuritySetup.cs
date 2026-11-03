using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.UI;
using Sls.Infrastructure;

namespace Sls.Web.Security;

public static class SecuritySetup
{
    public const string EntraIdMode = "EntraId", DevelopmentMode = "Development", WindowsMode = "Windows";

    /// <summary>
    /// Authentication:Mode =
    /// EntraId (default; Nelnet AD through Microsoft Entra ID),
    /// Windows (the visitor's own Windows account through Kerberos/NTLM; a stopgap for sharing the site on the
    /// Nelnet network until the Entra ID app registration exists, Q-52), or
    /// Development (signs in as Authentication:DevLogin; Development environment and this machine only).
    /// Every page requires a signed-in, active AppUser; Users pages also require an admin.
    /// </summary>
    public static IServiceCollection AddSlsWebSecurity(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = configuration.SignInMode();
        if (mode == DevelopmentMode)
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Development sign-in can only be used in the Development environment.");

            var login = configuration["Authentication:DevLogin"];
            if (string.IsNullOrWhiteSpace(login)) login = $@"{Environment.UserDomainName}\{Environment.UserName}";
            services.AddAuthentication(DevAuthenticationHandler.SchemeName)
                .AddScheme<DevAuthenticationOptions, DevAuthenticationHandler>(DevAuthenticationHandler.SchemeName, o => o.Login = login);
        }
        else if (mode == WindowsMode)
        {
            services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
        }
        else if (mode != EntraIdMode)
        {
            throw new InvalidOperationException($"Authentication:Mode must be {EntraIdMode}, {WindowsMode} or {DevelopmentMode}, not \"{mode}\".");
        }
        else
        {
            services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApp(configuration.GetSection("AzureAd"));
            services.Configure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                o => o.AccessDeniedPath = "/access-denied");
            services.AddControllersWithViews().AddMicrosoftIdentityUI(); // sign-out endpoint
        }

        services.AddTransient<IClaimsTransformation, AppUserClaimsTransformation>();
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireClaim(SlsClaims.UserId)
                .Build();
            options.AddPolicy(SlsPolicies.Admin, policy => policy
                .RequireClaim(SlsClaims.UserId)
                .RequireClaim(SlsClaims.IsAdmin, "true"));
        });

        services.AddHttpContextAccessor();
        services.AddScoped<CircuitUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CircuitUser>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, UserCircuitHandler>());
        return services;
    }

    public static string SignInMode(this IConfiguration configuration) => configuration["Authentication:Mode"] ?? EntraIdMode;

    public static bool UsesEntraId(this IConfiguration configuration) => configuration.SignInMode() == EntraIdMode;

    public static bool UsesDevelopmentSignIn(this IConfiguration configuration) => configuration.SignInMode() == DevelopmentMode;

    /// <summary>
    /// Development sign-in makes every visitor the developer, so it only answers requests from this machine.
    /// Anyone else gets a 403 explaining why, instead of the developer's access.
    /// </summary>
    public static IApplicationBuilder UseDevelopmentSignInGuard(this WebApplication app)
    {
        if (!app.Configuration.UsesDevelopmentSignIn()) return app;
        return app.Use(async (context, next) =>
        {
            if (IsThisMachine(context.Connection.RemoteIpAddress))
            {
                await next();
                return;
            }
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(
                "This copy of Scholarship Loan Servicing uses development sign-in, which signs everyone in as the developer, "
                + "so it only works on the developer's own computer. Ask them to run it with Windows sign-in to share it.");
        });
    }

    private static bool IsThisMachine(IPAddress? address) =>
        address is null // not a network connection (e.g. in-process tests)
        || IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    /// <summary>Windows sign-in refuses an unknown account with a bare 403; show the "no access yet" page instead.</summary>
    public static IApplicationBuilder UseWindowsAccessDeniedPage(this WebApplication app)
    {
        if (app.Configuration.SignInMode() != WindowsMode) return app;
        return app.UseStatusCodePages(context =>
        {
            if (context.HttpContext.Response.StatusCode == StatusCodes.Status403Forbidden)
                context.HttpContext.Response.Redirect("/access-denied");
            return Task.CompletedTask;
        });
    }
}
