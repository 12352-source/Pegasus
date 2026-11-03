using Sls.Domain;

namespace Sls.Application.Security;

/// <summary>
/// One user's effective N / I / U on every field: what they were granted, capped at the
/// field's maximum in <see cref="FieldCatalog"/>. No grant means N.
/// </summary>
public sealed class PermissionSet(int userId, bool isAdmin, IReadOnlyDictionary<FieldKey, string> grants)
{
    public static PermissionSet NoAccess(int userId) => new(userId, false, new Dictionary<FieldKey, string>());

    /// <summary>SYSTEM (jobs and loan loads): every field at its maximum, as PermissionGuard already exempts it.</summary>
    public static PermissionSet ForSystem() =>
        new(AppUser.SystemUserId, false, FieldCatalog.Entities.SelectMany(e => e.Fields)
            .ToDictionary(f => new FieldKey(f.Entity, f.Field), f => f.MaxAccess));

    public int UserId { get; } = userId;
    public bool IsAdmin { get; } = isAdmin;

    public string Access(string entity, string field)
    {
        var granted = grants.GetValueOrDefault(new FieldKey(entity, field), AccessLevels.None);
        var max = FieldCatalog.MaxAccess(entity, field);
        return Rank(granted) <= Rank(max) ? granted : max;
    }

    public bool CanView(string entity, string field) => Access(entity, field) != AccessLevels.None;
    public bool CanUpdate(string entity, string field) => Access(entity, field) == AccessLevels.Update;
    public bool CanCreate(string entity) => CanUpdate(entity, FieldCatalog.CreateField);
    public bool CanDelete(string entity) => CanUpdate(entity, FieldCatalog.DeleteField);

    /// <summary>
    /// Whether a page belongs in the user's menu: they can see at least one of its fields. The Loan Entry page is
    /// only for adding (Q-80), so Loan Load Batch › Add new records is what opens it.
    /// </summary>
    public bool CanViewPage(string page) =>
        page == FieldCatalog.LoanEntryPage
            ? CanCreate(nameof(LoanLoadBatch))
            : FieldCatalog.Entities.Where(e => e.Page == page)
                .Any(e => e.Fields.Any(f => !f.Field.StartsWith('_') && CanView(e.Entity, f.Field)));

    public static int Rank(string access) => access switch
    {
        AccessLevels.Update => 2,
        AccessLevels.Inquiry => 1,
        _ => 0,
    };
}
