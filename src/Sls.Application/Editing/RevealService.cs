using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Editing;

/// <summary>
/// The Reveal button (docs/03-security-and-permissions.md, rule 3): decrypts one [Sensitive] value for
/// a user who can view that field, and writes a "V" row to the audit log saying who looked at what.
/// The value itself is never logged.
/// </summary>
public class RevealService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>The full value, or null if there's none on file.</summary>
    public async Task<string?> RevealAsync<T>(int id, string field, CancellationToken ct = default) where T : AuditableEntity
    {
        var property = typeof(T).GetProperty(field);
        if (property?.GetCustomAttribute<SensitiveAttribute>() is null || property.PropertyType != typeof(byte[]))
            throw new ArgumentException($"{field} isn't a sensitive field.");

        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanView(typeof(T).Name, field))
            throw new FieldPermissionException([$"view {FieldCatalog.Humanize(typeof(T).Name)} › {FieldCatalog.Humanize(field)}"]);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Set<T>().FindAsync([id], ct) ?? throw new ValidationException("This record has been deleted.");
        if (property.GetValue(entity) is not byte[] { Length: > 0 } data) return null;

        db.AuditLogs.Add(new AuditLog
        {
            OccurredAtUtc = clock.GetUtcNow().UtcDateTime, UserId = currentUser.UserId, Action = AuditActions.Reveal,
            TableName = db.Model.FindEntityType(typeof(T))!.GetTableName()!, RecordKey = id.ToString(), FieldName = field,
        });
        await db.SaveChangesAsync(ct);
        return protector.Unprotect(data);
    }
}
