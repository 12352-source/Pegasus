using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

/// <summary>
/// The Deferment Types page (R-81, Q-134): in-school, forbearance, military, medical, unemployment and any others administrators add. A type's code
/// is fixed once added; a type that has been used can be switched off but not deleted. Interest always accrues, and no type has a maximum length.
/// </summary>
public class DefermentTypeService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public const int MaxPendingTermsDaysBefore = 365;

    public async Task<List<DefermentType>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.DefermentTypes.AsNoTracking().OrderBy(t => t.DefermentTypeCode).ToListAsync(ct);
    }

    public async Task SaveAsync(DefermentType edited, bool isNew, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        edited.DefermentTypeCode = edited.DefermentTypeCode.Trim().ToUpperInvariant();
        edited.Description = edited.Description.Trim();

        var type = isNew ? new DefermentType() : await db.DefermentTypes.FindAsync([edited.DefermentTypeCode], ct)
            ?? throw new ValidationException("This deferment type has been deleted.");
        var entry = isNew ? db.DefermentTypes.Add(type) : db.Entry(type);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (type.DefermentTypeCode.Length == 0) problems.Add("Enter a code.");
        else if (!type.DefermentTypeCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            problems.Add("A code can only have letters, digits, dashes and underscores.");
        else if (isNew && await db.DefermentTypes.AnyAsync(t => t.DefermentTypeCode == type.DefermentTypeCode, ct))
            problems.Add($"Deferment type {type.DefermentTypeCode} is already used.");
        if (type.Description.Length == 0) problems.Add("Enter a description.");
        if (type.PendingTermsDaysBefore is < 0 or > MaxPendingTermsDaysBefore)
            problems.Add($"Days before the end must be from 0 to {MaxPendingTermsDaysBefore}.");
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        await EntityEditing.SaveAsync(db, ct);
    }

    public async Task DeleteAsync(string code, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var type = await db.DefermentTypes.FindAsync([code], ct);
        if (type is null) return;
        if (await db.LoanDeferments.AnyAsync(d => d.DefermentTypeCode == code, ct))
            throw new ValidationException("Loans have been deferred with this type, so it can't be deleted. Untick Active to stop it being used.");
        if (await db.LoanProgramDefermentTypes.AnyAsync(a => a.DefermentTypeCode == code, ct)
            || await db.LoanPrograms.AnyAsync(p => p.LoadsIntoDefermentTypeCode == code, ct))
            throw new ValidationException("A loan program uses this type. Take it off the program first, or untick Active.");
        db.Entry(type).Property(t => t.RowVersion).OriginalValue = rowVersion;
        db.DefermentTypes.Remove(type);
        await EntityEditing.SaveAsync(db, ct);
    }
}
