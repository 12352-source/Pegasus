using Sls.Application.Security;

namespace Sls.Web.Components.Shared;

/// <summary>
/// What the user may do with each field of the record on screen. A record being added shows every
/// field as editable: adding needs only Add permission, and there's nothing to hide yet.
/// </summary>
public sealed record EditAccess(PermissionSet Permissions, string Entity, bool IsNew)
{
    public bool Visible(string field) => IsNew || Permissions.CanView(Entity, field);
    public bool Editable(string field) => IsNew || Permissions.CanUpdate(Entity, field);

    /// <summary>True when there's anything to save: a new record, or at least one field the user can update.</summary>
    public bool CanSave => IsNew || FieldCatalog.Find(Entity)!.Fields.Any(f => !f.Field.StartsWith('_') && Permissions.CanUpdate(Entity, f.Field));

    public EditAccess For(string entity, bool isNew) => new(Permissions, entity, isNew);
}
