using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Editing;

/// <param name="Record">Which row changed, e.g. "Lender DEMO" or "Late schedule step 12".</param>
public sealed record HistoryLine(
    DateTime OccurredAtUtc, string UserName, string Action, string Record, string? Field, string? OldValue, string? NewValue);

/// <summary>A child table whose rows belong to the record, found through their link to it.</summary>
public sealed record HistoryChild(Type Entity, string ParentField, string Label);

/// <summary>
/// The History tab: a record's audit trail, newest first. Fields the user has N on are left out.
/// Child rows (late schedule steps, rate entries) are included, even deleted ones, because their
/// link to the parent is recorded when they're added and removed.
/// </summary>
public class AuditHistoryService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    private const int MaxLines = 1000;

    public async Task<List<HistoryLine>> GetAsync(Type entity, string recordKey, string recordLabel,
        IReadOnlyList<HistoryChild>? children = null, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var parentTable = TableOf(db, entity);
        var tables = new Dictionary<string, (Type Entity, string Label)> { [parentTable] = (entity, recordLabel) };
        var query = db.AuditLogs.AsNoTracking().Where(a => a.TableName == parentTable && a.RecordKey == recordKey);

        foreach (var child in children ?? [])
        {
            var table = TableOf(db, child.Entity);
            tables[table] = (child.Entity, child.Label);
            var childKeys = db.AuditLogs.Where(a => a.TableName == table && a.FieldName == child.ParentField
                && (a.NewValue == recordKey || a.OldValue == recordKey)).Select(a => a.RecordKey);
            query = query.Concat(db.AuditLogs.AsNoTracking().Where(a => a.TableName == table && childKeys.Contains(a.RecordKey)));
        }

        var rows = await query.OrderByDescending(a => a.AuditLogId).Take(MaxLines).ToListAsync(ct);
        var userIds = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId))
            .ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);

        return rows
            .Where(r => r.FieldName is null || set.CanView(tables[r.TableName].Entity.Name, r.FieldName))
            .Select(r =>
            {
                var (type, label) = tables[r.TableName];
                return new HistoryLine(
                    r.OccurredAtUtc, names.GetValueOrDefault(r.UserId, $"User {r.UserId}"), ActionName(r.Action),
                    type == entity ? label : $"{label} {r.RecordKey}",
                    r.FieldName is null ? null : FieldCatalog.Humanize(r.FieldName), r.OldValue, r.NewValue);
            })
            .ToList();
    }

    private static string TableOf(SlsDbContext db, Type entity) => db.Model.FindEntityType(entity)!.GetTableName()!;

    private static string ActionName(string action) => action switch
    {
        AuditActions.Insert => "Added",
        AuditActions.Delete => "Deleted",
        AuditActions.Reveal => "Revealed",
        _ => "Changed",
    };

    public static string FormatKey(object key) => Convert.ToString(key, CultureInfo.InvariantCulture)!;
}
