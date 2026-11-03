namespace Sls.Domain;

/// <summary>A person who can sign in to the website (or the SYSTEM user for jobs and API loads).</summary>
public class AppUser : AuditableEntity
{
    /// <summary>Seeded by the first migration; owns everything written by jobs and the loan load API.</summary>
    public const int SystemUserId = 1;

    public int UserId { get; set; }
    public Guid? AdObjectId { get; set; }             // filled on first sign-in; null for SYSTEM
    public string AdLogin { get; set; } = "";         // e.g. NELNET\jdoe
    public string DisplayName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public bool IsAdmin { get; set; }

    public List<UserFieldPermission> FieldPermissions { get; set; } = [];
}

/// <summary>Shape shared by user permission rows and template rows.</summary>
public interface IFieldAccessRow
{
    string EntityName { get; set; }
    string FieldName { get; set; }
    string Access { get; set; }
}

/// <summary>N / I / U for one user on one field. No row means N.</summary>
public class UserFieldPermission : AuditableEntity, IFieldAccessRow
{
    public int UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string EntityName { get; set; } = "";      // e.g. Loan
    public string FieldName { get; set; } = "";       // e.g. PrincipalBalance, or _Create / _Delete
    public string Access { get; set; } = AccessLevels.None;
}

/// <summary>A named set of field permissions (e.g. "Call Center Rep") copied onto users.</summary>
public class PermissionTemplate : AuditableEntity
{
    public int PermissionTemplateId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }

    public List<PermissionTemplateField> Fields { get; set; } = [];
}

public class PermissionTemplateField : AuditableEntity, IFieldAccessRow
{
    public int PermissionTemplateId { get; set; }
    public PermissionTemplate Template { get; set; } = null!;
    public string EntityName { get; set; } = "";
    public string FieldName { get; set; } = "";
    public string Access { get; set; } = AccessLevels.None;
}

/// <summary>One changed field. Not an AuditableEntity: the audit trail is never itself edited.</summary>
public class AuditLog
{
    public long AuditLogId { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public int UserId { get; set; }
    public string TableName { get; set; } = "";
    public string RecordKey { get; set; } = "";
    public string? FieldName { get; set; }
    public string? OldValue { get; set; }             // sensitive fields: ***
    public string? NewValue { get; set; }
    public string Action { get; set; } = AuditActions.Update;
}
