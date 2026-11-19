using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Security;

public class FieldPermissionException(IReadOnlyList<string> problems)
    : Exception("You don't have permission to: " + string.Join("; ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// The server-side permission check (docs/03-security-and-permissions.md): runs before every
/// save, whatever screen or endpoint made the change. If any field in the save isn't allowed,
/// nothing is saved. SYSTEM (jobs and loan loads) is not restricted.
/// </summary>
public class PermissionGuard(
    ICurrentUser currentUser, IFieldPermissionService permissions, SaveAllowances allowances, ILogger<PermissionGuard> logger)
    : ISaveChangesGuard
{
    public void Check(DbContext context)
    {
        if (currentUser.UserId == AppUser.SystemUserId) return;
        Enforce(context.ChangeTracker, permissions.GetForCurrentUser());
    }

    public async Task CheckAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (currentUser.UserId == AppUser.SystemUserId) return;
        Enforce(context.ChangeTracker, await permissions.GetForCurrentUserAsync(cancellationToken));
    }

    private void Enforce(ChangeTracker tracker, PermissionSet set)
    {
        var problems = FindProblems(tracker, set, allowances);
        if (problems.Count == 0) return;
        logger.LogWarning("Save refused for user {UserId}: {Problems}", set.UserId, string.Join("; ", problems));
        throw new FieldPermissionException(problems);
    }

    internal static List<string> FindProblems(ChangeTracker tracker, PermissionSet set, SaveAllowances? allowances = null)
    {
        var problems = new List<string>();
        foreach (var entry in tracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is not AuditableEntity) continue; // the audit log itself
            // A timeline event is written by the service that did the thing, after that service's own checks; nobody adds one by hand. Changing or deleting one is still refused.
            if (entry.State == EntityState.Added && entry.Entity is LoanEvent) continue;
            var entity = entry.Metadata.ClrType.Name;

            if (FieldCatalog.AdminEntities.Contains(entity))
            {
                CheckAdminChange(entry, entity, set, problems);
                continue;
            }

            switch (entry.State)
            {
                case EntityState.Added when !set.CanCreate(entity) && allowances?.Allows(new FieldKey(entity, FieldCatalog.CreateField)) != true:
                    problems.Add($"add {FieldCatalog.Humanize(entity)} records");
                    break;
                case EntityState.Deleted when !set.CanDelete(entity) && allowances?.Allows(new FieldKey(entity, FieldCatalog.DeleteField)) != true:
                    problems.Add($"delete {FieldCatalog.Humanize(entity)} records");
                    break;
                case EntityState.Modified:
                    foreach (var property in entry.Properties)
                    {
                        var field = property.Metadata.Name;
                        if (property.IsModified && !AuditableEntity.StandardColumns.Contains(field) && !set.CanUpdate(entity, field)
                            && allowances?.Allows(new FieldKey(entity, field)) != true)
                            problems.Add($"update {FieldCatalog.Humanize(entity)} › {FieldCatalog.Humanize(field)}");
                    }
                    break;
            }
        }
        return problems;
    }

    private static void CheckAdminChange(EntityEntry entry, string entity, PermissionSet set, List<string> problems)
    {
        if (!set.IsAdmin)
        {
            problems.Add($"change {FieldCatalog.Humanize(entity)} (administrators only)");
            return;
        }

        // Administrators can't raise their own access or lock themselves out.
        switch (entry.Entity)
        {
            case UserFieldPermission p when p.UserId == set.UserId:
                problems.Add("change your own permissions");
                break;
            case AppUser u when u.UserId == set.UserId && entry.State == EntityState.Modified
                && (entry.Property(nameof(AppUser.IsAdmin)).IsModified || entry.Property(nameof(AppUser.IsActive)).IsModified):
                problems.Add("change your own administrator or active setting");
                break;
        }
    }
}
