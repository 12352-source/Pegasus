using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Web.Security;

/// <summary>
/// Matches the signed-in AD account to an active AppUser and adds its id, name and admin flag
/// as claims. Users are matched by AD object id; a new user is matched once by sign-in name,
/// and their object id is then stored so a later rename can't be mistaken for someone else.
/// No matching user means no claims, so every page refuses them.
/// </summary>
public sealed class AppUserClaimsTransformation(IDbContextFactory<SlsDbContext> dbFactory, TimeProvider clock)
    : IClaimsTransformation
{
    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true || principal.HasClaim(c => c.Type == SlsClaims.UserId))
            return principal;

        var objectIdText = principal.FindFirstValue(SlsClaims.EntraObjectId) ?? principal.FindFirstValue(SlsClaims.EntraObjectIdShort);
        Guid? objectId = Guid.TryParse(objectIdText, out var oid) ? oid : null;
        var login = principal.FindFirstValue("preferred_username") ?? principal.Identity.Name ?? "";

        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.AppUsers.AsNoTracking()
            .Where(u => u.IsActive && u.UserId != AppUser.SystemUserId)
            .Where(u => (objectId != null && u.AdObjectId == objectId) || (u.AdObjectId == null && u.AdLogin == login))
            .SingleOrDefaultAsync();
        if (user is null) return principal;

        if (user.AdObjectId is null && objectId is not null)
        {
            // ExecuteUpdate bypasses the permission check: linking an account isn't a user's edit.
            await db.AppUsers.Where(u => u.UserId == user.UserId).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.AdObjectId, objectId)
                .SetProperty(u => u.UpdatedAtUtc, clock.GetUtcNow().UtcDateTime)
                .SetProperty(u => u.UpdatedByUserId, AppUser.SystemUserId));
        }

        var result = principal.Clone();
        result.AddIdentity(new ClaimsIdentity(
        [
            new Claim(SlsClaims.UserId, user.UserId.ToString()),
            new Claim(SlsClaims.DisplayName, user.DisplayName),
            new Claim(SlsClaims.IsAdmin, user.IsAdmin ? "true" : "false"),
        ]));
        return result;
    }
}
