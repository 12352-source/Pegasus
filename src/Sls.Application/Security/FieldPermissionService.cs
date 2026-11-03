using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Security;

public interface IFieldPermissionService
{
    PermissionSet GetForCurrentUser();
    Task<PermissionSet> GetForCurrentUserAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads the signed-in user's permissions. Cached for a minute per scope (a website circuit),
/// so an administrator's change reaches an open session within a minute.
/// </summary>
public class FieldPermissionService(
    IServiceProvider services, ICurrentUser currentUser, TimeProvider clock) : IFieldPermissionService
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private PermissionSet? _cached;
    private DateTimeOffset _loadedAt;

    // Resolved on first use, not in the constructor: the DbContext options create the save
    // interceptors, which need this service, so taking the factory up front is a circular dependency.
    private IDbContextFactory<SlsDbContext> DbFactory => services.GetRequiredService<IDbContextFactory<SlsDbContext>>();

    public PermissionSet GetForCurrentUser()
    {
        if (currentUser.UserId == AppUser.SystemUserId) return PermissionSet.ForSystem();
        if (Fresh() is { } cached) return cached;
        using var db = DbFactory.CreateDbContext();
        var userId = currentUser.UserId;
        var user = db.AppUsers.AsNoTracking().Where(u => u.UserId == userId)
            .Select(u => new { u.IsActive, u.IsAdmin }).SingleOrDefault();
        var grants = db.UserFieldPermissions.AsNoTracking().Where(p => p.UserId == userId).ToList();
        return Store(userId, user?.IsActive == true, user?.IsAdmin == true, grants);
    }

    public async Task<PermissionSet> GetForCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId == AppUser.SystemUserId) return PermissionSet.ForSystem();
        if (Fresh() is { } cached) return cached;
        await using var db = await DbFactory.CreateDbContextAsync(cancellationToken);
        var userId = currentUser.UserId;
        var user = await db.AppUsers.AsNoTracking().Where(u => u.UserId == userId)
            .Select(u => new { u.IsActive, u.IsAdmin }).SingleOrDefaultAsync(cancellationToken);
        var grants = await db.UserFieldPermissions.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(cancellationToken);
        return Store(userId, user?.IsActive == true, user?.IsAdmin == true, grants);
    }

    private PermissionSet? Fresh() =>
        _cached is not null && _cached.UserId == currentUser.UserId && clock.GetUtcNow() - _loadedAt < CacheFor ? _cached : null;

    private PermissionSet Store(int userId, bool isActive, bool isAdmin, List<UserFieldPermission> grants)
    {
        _cached = isActive
            ? new PermissionSet(userId, isAdmin, grants.ToDictionary(g => new FieldKey(g.EntityName, g.FieldName), g => g.Access))
            : PermissionSet.NoAccess(userId);
        _loadedAt = clock.GetUtcNow();
        return _cached;
    }
}
