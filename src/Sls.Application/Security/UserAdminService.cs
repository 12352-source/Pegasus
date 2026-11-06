using Microsoft.EntityFrameworkCore;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Security;

public sealed record UserSummary(int UserId, string AdLogin, string DisplayName, bool IsActive, bool IsAdmin);

public sealed record TemplateSummary(int PermissionTemplateId, string Name, string? Description);

/// <summary>Maintains users, their field permissions and permission templates (Users page).</summary>
/// <remarks>
/// Reads check the caller is still an active administrator (security check, 2026-11-06): a user demoted or switched
/// off while their page is open can no longer list users or permissions. Saves are checked by PermissionGuard.
/// </remarks>
public class UserAdminService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    private async Task RequireAdminAsync(CancellationToken ct)
    {
        var me = await permissions.GetForCurrentUserAsync(ct);
        if (!me.IsAdmin && me.UserId != AppUser.SystemUserId)
            throw new UnauthorizedAccessException("Only administrators can see users and permissions.");
    }

    public async Task<List<UserSummary>> ListUsersAsync(CancellationToken ct = default)
    {
        await RequireAdminAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AppUsers.AsNoTracking()
            .Where(u => u.UserId != AppUser.SystemUserId && !u.AdLogin.StartsWith(LoanLoad.ApiClientService.UserLoginPrefix)) // API keys' users are on the API Clients page
            .OrderBy(u => u.DisplayName)
            .Select(u => new UserSummary(u.UserId, u.AdLogin, u.DisplayName, u.IsActive, u.IsAdmin))
            .ToListAsync(ct);
    }

    public async Task<int> AddUserAsync(string adLogin, string displayName, bool isAdmin, CancellationToken ct = default)
    {
        adLogin = adLogin.Trim();
        displayName = displayName.Trim();
        if (adLogin.Length == 0) throw new ArgumentException("Enter the user's sign-in name.");
        if (adLogin.StartsWith(LoanLoad.ApiClientService.UserLoginPrefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Sign-in names starting with {LoanLoad.ApiClientService.UserLoginPrefix} are kept for API keys.");
        if (displayName.Length == 0) displayName = adLogin;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.AppUsers.AnyAsync(u => u.AdLogin == adLogin, ct))
            throw new ArgumentException($"{adLogin} is already a user.");

        var user = new AppUser { AdLogin = adLogin, DisplayName = displayName, IsAdmin = isAdmin };
        db.AppUsers.Add(user);
        await db.SaveChangesAsync(ct);
        return user.UserId;
    }

    public async Task UpdateUserAsync(int userId, string displayName, bool isActive, bool isAdmin, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.SingleAsync(u => u.UserId == userId, ct);
        user.DisplayName = displayName.Trim().Length > 0 ? displayName.Trim() : user.AdLogin;
        user.IsActive = isActive;
        user.IsAdmin = isAdmin;
        await db.SaveChangesAsync(ct);
    }

    public async Task<Dictionary<FieldKey, string>> GetUserPermissionsAsync(int userId, CancellationToken ct = default)
    {
        await RequireAdminAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.UserFieldPermissions.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(ct);
        return ToDictionary(rows);
    }

    public async Task SaveUserPermissionsAsync(int userId, IReadOnlyDictionary<FieldKey, string> access, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var existing = await db.UserFieldPermissions.Where(p => p.UserId == userId).ToListAsync(ct);
        Sync(db.UserFieldPermissions, existing, access, key => new UserFieldPermission { UserId = userId });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<TemplateSummary>> ListTemplatesAsync(CancellationToken ct = default)
    {
        await RequireAdminAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PermissionTemplates.AsNoTracking().OrderBy(t => t.Name)
            .Select(t => new TemplateSummary(t.PermissionTemplateId, t.Name, t.Description))
            .ToListAsync(ct);
    }

    public async Task<Dictionary<FieldKey, string>> GetTemplatePermissionsAsync(int templateId, CancellationToken ct = default)
    {
        await RequireAdminAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.PermissionTemplateFields.AsNoTracking().Where(f => f.PermissionTemplateId == templateId).ToListAsync(ct);
        return ToDictionary(rows);
    }

    /// <summary>Creates the template when <paramref name="templateId"/> is null. Returns its id.</summary>
    public async Task<int> SaveTemplateAsync(int? templateId, string name, string? description,
        IReadOnlyDictionary<FieldKey, string> access, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a template name.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.PermissionTemplates.AnyAsync(t => t.Name == name && t.PermissionTemplateId != templateId, ct))
            throw new ArgumentException($"A template named {name} already exists.");

        PermissionTemplate template;
        List<PermissionTemplateField> existing;
        if (templateId is null)
        {
            template = new PermissionTemplate();
            db.PermissionTemplates.Add(template);
            existing = [];
        }
        else
        {
            template = await db.PermissionTemplates.SingleAsync(t => t.PermissionTemplateId == templateId, ct);
            existing = await db.PermissionTemplateFields.Where(f => f.PermissionTemplateId == templateId).ToListAsync(ct);
        }
        template.Name = name;
        template.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        Sync(db.PermissionTemplateFields, existing, access, key => new PermissionTemplateField { Template = template });
        await db.SaveChangesAsync(ct);
        return template.PermissionTemplateId;
    }

    private static Dictionary<FieldKey, string> ToDictionary(IEnumerable<IFieldAccessRow> rows) =>
        rows.ToDictionary(r => new FieldKey(r.EntityName, r.FieldName), r => r.Access);

    /// <summary>
    /// Makes the stored rows match <paramref name="desired"/>, changing only what differs so the
    /// audit log shows exactly what an administrator changed. N is stored as "no row".
    /// </summary>
    private static void Sync<T>(DbSet<T> set, List<T> existing, IReadOnlyDictionary<FieldKey, string> desired, Func<FieldKey, T> create)
        where T : class, IFieldAccessRow
    {
        var wanted = desired
            .Where(d => d.Value != AccessLevels.None && FieldCatalog.Contains(d.Key))
            .ToDictionary(d => d.Key, d => d.Value);

        foreach (var row in existing)
        {
            var key = new FieldKey(row.EntityName, row.FieldName);
            if (!wanted.Remove(key, out var access)) set.Remove(row);
            else if (row.Access != access) row.Access = access;
        }

        foreach (var (key, access) in wanted)
        {
            var row = create(key);
            row.EntityName = key.Entity;
            row.FieldName = key.Field;
            row.Access = access;
            set.Add(row);
        }
    }
}
