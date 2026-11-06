using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Sls.Domain;

namespace Sls.Infrastructure;

/// <summary>
/// Writes the AuditLog: one row per changed field on update, and one row per filled-in field
/// on insert or delete (so the history shows what a new or removed row held).
/// The audit rows are saved in the same transaction as the change, so neither can exist
/// without the other. Sensitive and binary values are recorded as ***.
/// </summary>
public class AuditLogInterceptor(ICurrentUser currentUser, TimeProvider clock) : SaveChangesInterceptor
{
    public const string Masked = "***";
    private const int MaxValueLength = 4000;

    private sealed class PendingAudit
    {
        public List<AuditLog> Logs { get; } = [];
        public List<(EntityEntry Entry, AuditLog Log)> Inserts { get; } = [];
        /// <summary>Changed foreign keys that point at a row added in the same save: the real key is only known afterwards.</summary>
        public List<(PropertyEntry Property, AuditLog Log)> NewKeys { get; } = [];
        public IDbContextTransaction? OwnedTransaction { get; set; }
        public bool Writing { get; set; }
    }

    private readonly ConditionalWeakTable<DbContext, PendingAudit> _pending = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (Begin(eventData.Context) is (var context, var pending) && context.Database.CurrentTransaction is null)
            pending.OwnedTransaction = context.Database.BeginTransaction();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Begin(eventData.Context) is (var context, var pending) && context.Database.CurrentTransaction is null)
            pending.OwnedTransaction = await context.Database.BeginTransactionAsync(cancellationToken);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (Ready(eventData.Context) is (var context, var pending))
        {
            try
            {
                context.SaveChanges();
                pending.OwnedTransaction?.Commit();
            }
            finally { End(context, pending); }
        }
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (Ready(eventData.Context) is (var context, var pending))
        {
            try
            {
                await context.SaveChangesAsync(cancellationToken);
                if (pending.OwnedTransaction is not null) await pending.OwnedTransaction.CommitAsync(cancellationToken);
            }
            finally { End(context, pending); }
        }
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Abandon(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Abandon(eventData.Context);
        return Task.CompletedTask;
    }

    /// <summary>Records what is about to change. Returns null when there is nothing to audit.</summary>
    private (DbContext, PendingAudit)? Begin(DbContext? context)
    {
        if (context is null) return null;
        if (_pending.TryGetValue(context, out var existing) && existing.Writing) return null; // the audit save itself

        var pending = new PendingAudit();
        var now = clock.GetUtcNow().UtcDateTime;
        var userId = currentUser.UserId;

        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.Metadata.ClrType.GetCustomAttribute<NotAuditedAttribute>() is not null) continue; // explained elsewhere (Q-60)
            var table = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name;
            AuditLog Log(string action, string? field = null, string? oldValue = null, string? newValue = null) => new()
            {
                OccurredAtUtc = now, UserId = userId, TableName = table, Action = action,
                RecordKey = KeyOf(entry), FieldName = field, OldValue = oldValue, NewValue = newValue,
            };

            switch (entry.State)
            {
                // Inserts and deletes record every field's value, so history shows what a row held.
                case EntityState.Added:
                    // New keys (and foreign keys to new parents) aren't known until after the insert.
                    pending.Inserts.Add((entry, Log(AuditActions.Insert)));
                    break;
                case EntityState.Deleted:
                    pending.Logs.AddRange(FieldValues(entry, current: false)
                        .Select(v => Log(AuditActions.Delete, v.Field, oldValue: v.Value)).DefaultIfEmpty(Log(AuditActions.Delete)));
                    break;
                case EntityState.Modified:
                    foreach (var property in entry.Properties)
                    {
                        if (!property.IsModified || AuditableEntity.StandardColumns.Contains(property.Metadata.Name) || IsNotAudited(property)) continue;
                        var oldValue = Format(property, property.OriginalValue);
                        if (property.IsTemporary)
                        {
                            // e.g. a loan moved into a billing group started in the same save: record the group's real id later.
                            pending.NewKeys.Add((property, Log(AuditActions.Update, property.Metadata.Name, oldValue)));
                            continue;
                        }
                        var newValue = Format(property, property.CurrentValue);
                        if (oldValue != newValue || IsMasked(property))
                            pending.Logs.Add(Log(AuditActions.Update, property.Metadata.Name, oldValue, newValue));
                    }
                    break;
            }
        }

        if (pending.Logs.Count == 0 && pending.Inserts.Count == 0 && pending.NewKeys.Count == 0) return null;
        _pending.AddOrUpdate(context, pending);
        return (context, pending);
    }

    /// <summary>After the main save: write the inserted rows' values and queue the audit rows for saving.</summary>
    private (DbContext, PendingAudit)? Ready(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending) || pending.Writing) return null;
        foreach (var (entry, template) in pending.Inserts)
        {
            var key = KeyOf(entry);
            AuditLog Row(string? field, string? value) => new()
            {
                OccurredAtUtc = template.OccurredAtUtc, UserId = template.UserId, TableName = template.TableName,
                Action = AuditActions.Insert, RecordKey = key, FieldName = field, NewValue = value,
            };
            pending.Logs.AddRange(FieldValues(entry, current: true).Select(v => Row(v.Field, v.Value)).DefaultIfEmpty(Row(null, null)));
        }
        foreach (var (property, log) in pending.NewKeys)
        {
            log.NewValue = Format(property, property.CurrentValue);
            pending.Logs.Add(log);
        }
        context.Set<AuditLog>().AddRange(pending.Logs);
        pending.Writing = true;
        return (context, pending);
    }

    private void End(DbContext context, PendingAudit pending)
    {
        pending.OwnedTransaction?.Dispose(); // rolls back if not committed
        _pending.Remove(context);
    }

    private void Abandon(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending) || pending.Writing) return;
        End(context, pending);
    }

    /// <summary>The row's non-empty fields, leaving out the key (it's the RecordKey) and the standard columns.</summary>
    private static IEnumerable<(string Field, string Value)> FieldValues(EntityEntry entry, bool current) =>
        from property in entry.Properties
        where !property.Metadata.IsPrimaryKey() && !AuditableEntity.StandardColumns.Contains(property.Metadata.Name) && !IsNotAudited(property)
        let value = Format(property, current ? property.CurrentValue : property.OriginalValue)
        where value is not null
        select (property.Metadata.Name, value);

    private static string KeyOf(EntityEntry entry) =>
        string.Join("|", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue));

    private static bool IsNotAudited(PropertyEntry property) =>
        property.Metadata.PropertyInfo?.GetCustomAttribute<NotAuditedAttribute>() is not null;

    private static bool IsMasked(PropertyEntry property) =>
        property.Metadata.ClrType == typeof(byte[])
        || property.Metadata.PropertyInfo?.GetCustomAttribute<SensitiveAttribute>() is not null;

    private static string? Format(PropertyEntry property, object? value)
    {
        if (value is null) return null;
        if (IsMasked(property)) return Masked;
        var text = value switch
        {
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime t => t.ToString("O", CultureInfo.InvariantCulture),
            // To the column's decimal places, so 5 and 5.000000 read the same whether typed or loaded.
            decimal m when property.Metadata.GetScale() is { } scale => m.ToString("F" + scale, CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
        return text is { Length: > MaxValueLength } ? text[..MaxValueLength] : text;
    }
}
