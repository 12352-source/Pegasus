using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Sls.Infrastructure;

namespace Sls.Web.Security;

/// <summary>
/// The signed-in user for services (the permission check, created/updated stamping, the audit
/// log). Inside a Blazor circuit it is kept current by <see cref="UserCircuitHandler"/>; on a
/// plain HTTP request it falls back to the request's user.
/// </summary>
public sealed class CircuitUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? _principal;

    public ClaimsPrincipal Principal
    {
        get => _principal ?? httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();
        set => _principal = value;
    }

    public int UserId => int.TryParse(Principal.FindFirstValue(SlsClaims.UserId), out var id)
        ? id
        : throw new InvalidOperationException("There is no signed-in application user.");
}

/// <summary>Copies the circuit's authentication state into <see cref="CircuitUser"/> (Microsoft's documented pattern).</summary>
internal sealed class UserCircuitHandler(AuthenticationStateProvider authenticationStateProvider, CircuitUser user)
    : CircuitHandler, IDisposable
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationChanged;
        return base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override async Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await authenticationStateProvider.GetAuthenticationStateAsync();
        user.Principal = state.User;
    }

    private void OnAuthenticationChanged(Task<AuthenticationState> task)
    {
        _ = Update();

        async Task Update()
        {
            var state = await task;
            user.Principal = state.User;
        }
    }

    public void Dispose() => authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationChanged;
}
