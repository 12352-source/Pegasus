namespace Sls.Domain;

/// <summary>
/// The standard columns every table carries (docs/02-data-model.md). They are set by the
/// save interceptor in Sls.Infrastructure, never by hand.
/// </summary>
public abstract class AuditableEntity
{
    public static readonly IReadOnlySet<string> StandardColumns = new HashSet<string>
    {
        nameof(CreatedAtUtc), nameof(CreatedByUserId), nameof(UpdatedAtUtc), nameof(UpdatedByUserId), nameof(RowVersion),
    };

    public DateTime CreatedAtUtc { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int UpdatedByUserId { get; set; }

    /// <summary>Changes on every update; stops two users silently overwriting each other.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Marks a field whose value must never appear in logs or the audit trail (written as ***).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveAttribute : Attribute;

/// <summary>
/// Left out of the field-by-field AuditLog because another record already explains every change
/// (Q-60: daily interest rows explain a loan's accrued interest).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
public sealed class NotAuditedAttribute : Attribute;
