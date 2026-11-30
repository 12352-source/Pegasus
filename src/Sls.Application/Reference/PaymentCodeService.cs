using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reference;

/// <summary>
/// The Payment Codes page (Q-91): the codes staff choose from when posting a payment. A code's name and method
/// are fixed once added; a code that's been used can be switched off but not deleted.
/// </summary>
public class PaymentCodeService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<List<PaymentApplicationCode>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PaymentApplicationCodes.AsNoTracking().OrderBy(c => c.ApplicationCode).ToListAsync(ct);
    }

    public async Task SaveAsync(PaymentApplicationCode edited, bool isNew, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        edited.ApplicationCode = edited.ApplicationCode.Trim().ToUpperInvariant();
        edited.Description = edited.Description.Trim();

        var code = isNew ? new PaymentApplicationCode() : await db.PaymentApplicationCodes.FindAsync([edited.ApplicationCode], ct)
            ?? throw new ValidationException("This payment code has been deleted.");
        var entry = isNew ? db.PaymentApplicationCodes.Add(code) : db.Entry(code);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (code.ApplicationCode.Length == 0) problems.Add("Enter a code.");
        else if (!code.ApplicationCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            problems.Add("A code can only have letters, digits, dashes and underscores.");
        else if (isNew && await db.PaymentApplicationCodes.AnyAsync(c => c.ApplicationCode == code.ApplicationCode, ct))
            problems.Add($"Payment code {code.ApplicationCode} is already used.");
        if (code.Description.Length == 0) problems.Add("Enter a description.");
        if (!ApplicationMethods.All.Contains(code.ApplicationMethod)) problems.Add("Choose how the payment is applied.");
        // A forgiveness code (R-120) applies the standard way: late fees, then interest, then principal. Once payments use it,
        // whether it is a forgiveness can't change, or last year's forgiveness total (and the 1099) would change with it.
        if (code.IsForgiveness && code.AdvancesDueDate)
            problems.Add("A forgiveness doesn't move the due date. Untick Moves due date.");
        if (code.IsForgiveness && code.ApplicationMethod != ApplicationMethods.Standard)
            problems.Add("A forgiveness code is applied the standard way (late fees, then interest, then principal).");
        if (!isNew && entry.Property(c => c.IsForgiveness).IsModified && await db.Payments.AnyAsync(p => p.ApplicationCode == code.ApplicationCode, ct))
            problems.Add("Payments have been posted with this code, so whether it is a forgiveness code can't be changed. Add a new code instead.");
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        await EntityEditing.SaveAsync(db, ct);
    }

    public async Task DeleteAsync(string applicationCode, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var code = await db.PaymentApplicationCodes.FindAsync([applicationCode], ct);
        if (code is null) return;
        if (await db.Payments.AnyAsync(p => p.ApplicationCode == applicationCode, ct))
            throw new ValidationException("Payments have been posted with this code, so it can't be deleted. Untick Active to stop it being used.");
        db.Entry(code).Property(c => c.RowVersion).OriginalValue = rowVersion;
        db.PaymentApplicationCodes.Remove(code);
        await EntityEditing.SaveAsync(db, ct);
    }
}
