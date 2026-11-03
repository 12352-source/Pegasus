using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Application.Editing;

/// <summary>A save was refused because the data isn't valid. Nothing was saved.</summary>
public class ValidationException(IReadOnlyList<string> problems) : Exception(string.Join(" ", problems))
{
    public const string ChangedByOthers =
        "Someone else changed this record while you were editing it. Reload it, then make your change again.";

    public ValidationException(string problem) : this([problem]) { }

    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// Shared steps for the maintenance pages' save methods: copy a page's edited copy of a record onto
/// the tracked one, check it fits the columns, and save with the row-version check.
/// </summary>
internal static class EntityEditing
{
    /// <summary>
    /// Copies <paramref name="source"/>'s values onto the tracked <paramref name="target"/>. For a new
    /// record every field is copied (adding needs only Add permission); otherwise only the fields the
    /// user can update, so a stale value in a read-only box can't trip the permission check. Strings
    /// are trimmed and blank optional ones become null. [Sensitive] fields are left to the caller.
    /// </summary>
    public static void CopyEdits<T>(EntityEntry<T> target, T source, PermissionSet permissions, bool isNew) where T : AuditableEntity
    {
        var entity = typeof(T).Name;
        foreach (var property in target.Properties)
        {
            var meta = property.Metadata;
            if (meta.PropertyInfo is not { } info || AuditableEntity.StandardColumns.Contains(meta.Name)) continue;
            if (info.GetCustomAttribute<SensitiveAttribute>() is not null) continue;
            if (isNew ? meta.IsPrimaryKey() && meta.ValueGenerated != ValueGenerated.Never
                      : meta.IsKey() || !permissions.CanUpdate(entity, meta.Name)) continue;

            var value = info.GetValue(source);
            if (value is string text)
            {
                text = text.Trim();
                value = text.Length == 0 && meta.IsNullable ? null : text;
            }
            property.CurrentValue = value;
        }

        // Saves only if the row is unchanged since the page loaded it.
        if (!isNew) target.Property(e => e.RowVersion).OriginalValue = source.RowVersion;
    }

    /// <summary>Text that's too long, and amounts with more decimals or digits than the column holds.</summary>
    public static void CheckColumnSizes(EntityEntry entry, List<string> problems)
    {
        foreach (var property in entry.Properties)
        {
            var meta = property.Metadata;
            var label = FieldCatalog.Humanize(meta.Name);
            switch (property.CurrentValue)
            {
                case string s when meta.GetMaxLength() is { } max && s.Length > max:
                    problems.Add($"{label} can be at most {max} characters.");
                    break;
                case decimal d when meta.GetPrecision() is { } precision && meta.GetScale() is { } scale:
                    if (decimal.Round(d, scale) != d)
                        problems.Add($"{label} can have at most {scale} decimal places.");
                    else if (Math.Abs(d) >= Pow10(precision - scale))
                        problems.Add($"{label} is too large.");
                    break;
            }
        }
    }

    private static decimal Pow10(int digits)
    {
        var result = 1m;
        for (var i = 0; i < digits; i++) result *= 10;
        return result;
    }

    public static void ThrowIfAny(List<string> problems)
    {
        if (problems.Count > 0) throw new ValidationException(problems);
    }

    public static async Task SaveAsync(DbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ValidationException(ValidationException.ChangedByOthers); }
    }
}
