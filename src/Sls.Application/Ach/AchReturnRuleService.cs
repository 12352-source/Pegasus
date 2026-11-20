using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

/// <summary>
/// The ACH Return Rules page (docs/02-data-model.md, "AchReturnRule", R-113, Q-163): what happens after each Nacha return code, kept as data staff can change.
/// A code is fixed once added. Deleting a rule makes that code a review (as any code not in the table is).
/// </summary>
public partial class AchReturnRuleService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    [GeneratedRegex("^R[0-9]{2}$")]
    private static partial Regex CodePattern();

    public async Task<List<AchReturnRule>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AchReturnRules.AsNoTracking().OrderBy(r => r.ReasonCode).ToListAsync(ct);
    }

    public static string ActionText(string action) => action switch
    {
        AchReturnActions.Retry => "Retry: stays on ACH, the debit may be tried again",
        AchReturnActions.StopAch => "Stop ACH: take the borrower off ACH",
        AchReturnActions.Review => "Review: take off ACH and list for a person",
        AchReturnActions.None => "None: record the return only",
        _ => action,
    };

    public async Task SaveAsync(AchReturnRule edited, bool isNew, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        edited.ReasonCode = edited.ReasonCode.Trim().ToUpperInvariant();
        edited.Description = edited.Description.Trim();

        var rule = isNew ? new AchReturnRule() : await db.AchReturnRules.FindAsync([edited.ReasonCode], ct) ?? throw new ValidationException("This return rule has been deleted.");
        var entry = isNew ? db.AchReturnRules.Add(rule) : db.Entry(rule);
        EntityEditing.CopyEdits(entry, edited, set, isNew);

        var problems = new List<string>();
        if (!CodePattern().IsMatch(rule.ReasonCode)) problems.Add("A return code is R and two digits, like R01.");
        else if (isNew && await db.AchReturnRules.AnyAsync(r => r.ReasonCode == rule.ReasonCode, ct)) problems.Add($"Return code {rule.ReasonCode} already has a rule.");
        if (rule.Description.Length == 0) problems.Add("Enter a description.");
        if (!AchReturnActions.All.Contains(rule.Action)) problems.Add("Choose what happens after this return.");
        if (rule.Action == AchReturnActions.Retry)
        {
            if (rule.MaxRetries is null or 0) problems.Add("Enter how many times a debit may be retried (1 to 9).");
            else if (rule.MaxRetries > 9) problems.Add("A debit may be retried at most 9 times.");
        }
        else rule.MaxRetries = null;
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        await EntityEditing.SaveAsync(db, ct);
    }

    public async Task DeleteAsync(string reasonCode, byte[] rowVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rule = await db.AchReturnRules.FindAsync([reasonCode], ct);
        if (rule is null) return;
        db.Entry(rule).Property(r => r.RowVersion).OriginalValue = rowVersion;
        db.AchReturnRules.Remove(rule);
        await EntityEditing.SaveAsync(db, ct);
    }
}
