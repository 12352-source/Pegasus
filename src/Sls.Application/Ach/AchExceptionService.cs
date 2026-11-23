using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

/// <summary>A return that needs a person: no matching debit, a different amount, a payment that couldn't be reversed, or a rule that says review.</summary>
public sealed record AchReturnException(int AchReturnId, byte[] RowVersion, string LenderCode, string ReasonCode, string ReasonText, string Disposition, string For, decimal Amount,
    string OriginalTraceNumber, string? Problem, string Action, int AgeDays, DateOnly Received, bool Aged);

/// <summary>A debit that was built but couldn't be posted as a payment.</summary>
public sealed record AchEntryException(int AchEntryId, byte[] RowVersion, string LenderCode, string For, string TraceNumber, decimal Amount, DateOnly? EffectiveDate, string? Problem, int AgeDays, bool Aged);

/// <summary>A file the bank sent that was refused, or a built file that couldn't be written to the outbound folder.</summary>
public sealed record AchFileException(int AchFileId, byte[] RowVersion, string LenderCode, string Direction, string FileName, string? Problem, int AgeDays, bool Aged);

/// <summary>A bank's correction for future debits, waiting for staff.</summary>
public sealed record AchNoticeRow(int AchNotificationId, byte[] RowVersion, string LenderCode, string ChangeCode, string ChangeText, bool CanApply, string For, string OriginalTraceNumber, int AgeDays, bool Aged);

public sealed record AchExceptionList(IReadOnlyList<AchReturnException> Returns, IReadOnlyList<AchEntryException> Entries, IReadOnlyList<AchFileException> Files, IReadOnlyList<AchNoticeRow> Notices,
    bool CanResolve, bool CanReviewNotices)
{
    public int Total => Returns.Count + Entries.Count + Files.Count + Notices.Count;
    /// <summary>Items older than <see cref="AchExceptionService.AgedAfterBankingDays"/> banking days (Q-167 c, answered 2026-11-23).</summary>
    public int AgedCount => Returns.Count(r => r.Aged) + Entries.Count(e => e.Aged) + Files.Count(x => x.Aged) + Notices.Count(n => n.Aged);
}

/// <summary>
/// The ACH Exceptions page (docs/02-data-model.md, "ACH files", R-115): everything from the ACH jobs that needs a person, oldest first, and how staff mark it handled.
/// Applying or rejecting a notification of change is <see cref="AchReturnService"/>.
/// </summary>
public class AchExceptionService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser, BusinessClock business)
{
    public const int MaxNoteLength = 500;
    /// <summary>An item is "aged" once it has waited more than this many banking days (Q-167 c, answered 2026-11-23).</summary>
    public const int AgedAfterBankingDays = 2;

    private static readonly Dictionary<string, string> ChangeTexts = new()
    {
        ["C01"] = "Incorrect account number", ["C02"] = "Incorrect routing number", ["C03"] = "Incorrect routing and account numbers", ["C05"] = "Incorrect transaction code (checking or savings)",
        ["C06"] = "Incorrect account number and transaction code", ["C07"] = "Incorrect routing number, account number and transaction code",
    };

    private int Age(DateTime utc) => Math.Max(0, business.Today.DayNumber - DateOnly.FromDateTime(business.ToBusinessTime(utc)).DayNumber);

    private bool IsAged(DateTime utc) => BankingDays.Between(DateOnly.FromDateTime(business.ToBusinessTime(utc)), business.Today) > AgedAfterBankingDays;

    public async Task<AchExceptionList> ListAsync(CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanViewPage(FieldCatalog.AchExceptionsPage)) throw new FieldPermissionException(["see ACH exceptions"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var returns = await db.AchReturns.AsNoTracking().Where(r => r.ResolvedDate == null && (r.Disposition == AchReturnDispositions.Unmatched || r.Disposition == AchReturnDispositions.Review))
            .OrderBy(r => r.AchReturnId).Select(r => new { r.AchReturnId, r.RowVersion, r.AchFile.Lender.LenderCode, r.ReasonCode, r.Disposition, r.AchEntryId, r.Amount, r.OriginalTraceNumber, r.Problem, r.ReturnRuleAction, r.CreatedAtUtc }).ToListAsync(ct);
        var entryIds = returns.Where(r => r.AchEntryId != null).Select(r => r.AchEntryId!.Value).ToList();
        var matched = await db.AchEntries.AsNoTracking().Where(e => entryIds.Contains(e.AchEntryId)).ToListAsync(ct);
        var rules = await db.AchReturnRules.AsNoTracking().ToDictionaryAsync(r => r.ReasonCode, r => r.Description, ct);

        var problemEntries = await db.AchEntries.AsNoTracking().Include(e => e.AchFile).ThenInclude(f => f.Lender).Where(e => e.Status == AchEntryStatuses.Problem && e.ResolvedDate == null).OrderBy(e => e.AchEntryId).ToListAsync(ct);
        var notices = await db.AchNotifications.AsNoTracking().Where(n => n.Status == AchNotificationStatuses.Pending).OrderBy(n => n.AchNotificationId)
            .Select(n => new { n.AchNotificationId, n.RowVersion, n.AchFile.Lender.LenderCode, n.ChangeCode, n.AchEntryId, n.OriginalTraceNumber, n.CreatedAtUtc }).ToListAsync(ct);
        var noticeEntryIds = notices.Where(n => n.AchEntryId != null).Select(n => n.AchEntryId!.Value).ToList();
        var noticeEntries = await db.AchEntries.AsNoTracking().Where(e => noticeEntryIds.Contains(e.AchEntryId)).ToListAsync(ct);

        var labels = await AchFileService.LabelsAsync(db, [.. matched, .. problemEntries, .. noticeEntries], ct);
        var files = await db.AchFiles.AsNoTracking().Where(f => f.ResolvedDate == null && f.Problem != null && (f.Direction == AchFileDirections.Return ? f.Status == AchFileStatuses.Rejected : true))
            .OrderBy(f => f.AchFileId).Select(f => new { f.AchFileId, f.RowVersion, f.Lender.LenderCode, f.Direction, f.FileName, f.Problem, f.CreatedAtUtc }).ToListAsync(ct);

        return new AchExceptionList(
            [.. returns.Select(r => new AchReturnException(r.AchReturnId, r.RowVersion, r.LenderCode, r.ReasonCode, rules.GetValueOrDefault(r.ReasonCode) ?? "Not in the return rules table", r.Disposition,
                r.AchEntryId is { } id ? labels.GetValueOrDefault(id) ?? "" : "no matching debit", r.Amount, r.OriginalTraceNumber, r.Problem, r.ReturnRuleAction ?? "", Age(r.CreatedAtUtc), DateOnly.FromDateTime(business.ToBusinessTime(r.CreatedAtUtc)), IsAged(r.CreatedAtUtc)))],
            [.. problemEntries.Select(e => new AchEntryException(e.AchEntryId, e.RowVersion, e.AchFile.Lender.LenderCode, labels.GetValueOrDefault(e.AchEntryId) ?? "", e.TraceNumber, e.Amount, e.AchFile.EffectiveEntryDate, e.Problem, Age(e.CreatedAtUtc), IsAged(e.CreatedAtUtc)))],
            [.. files.Select(f => new AchFileException(f.AchFileId, f.RowVersion, f.LenderCode, f.Direction, f.FileName, f.Problem, Age(f.CreatedAtUtc), IsAged(f.CreatedAtUtc)))],
            [.. notices.Select(n => new AchNoticeRow(n.AchNotificationId, n.RowVersion, n.LenderCode, n.ChangeCode, ChangeTexts.GetValueOrDefault(n.ChangeCode) ?? "A change", AchReturnService.SupportedChangeCodes.Contains(n.ChangeCode),
                n.AchEntryId is { } id ? labels.GetValueOrDefault(id) ?? "" : "no matching debit", n.OriginalTraceNumber, Age(n.CreatedAtUtc), IsAged(n.CreatedAtUtc)))],
            set.CanUpdate(nameof(AchReturn), nameof(AchReturn.ResolvedDate)), set.CanUpdate(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.Status)));
    }

    private static readonly FieldKey[] AllowedWithResolution =
    [
        new(nameof(AchReturn), nameof(AchReturn.ResolvedByUserId)), new(nameof(AchReturn), nameof(AchReturn.ResolutionNote)),
        new(nameof(AchEntry), nameof(AchEntry.ResolvedByUserId)), new(nameof(AchEntry), nameof(AchEntry.ResolutionNote)),
        new(nameof(AchFile), nameof(AchFile.ResolvedByUserId)), new(nameof(AchFile), nameof(AchFile.ResolutionNote)),
    ];

    private async Task<string> CheckAsync(string entity, string? note, CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(entity, nameof(AchReturn.ResolvedDate))) throw new FieldPermissionException(["mark ACH exceptions handled (Resolved Date)"]);
        var text = note?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter what was done about it.");
        if (text.Length > MaxNoteLength) throw new ValidationException($"The note can be at most {MaxNoteLength} characters.");
        return text;
    }

    /// <summary>Marks a return handled, with what was done. It leaves the exceptions list; the return stays as it was.</summary>
    public async Task ResolveReturnAsync(int id, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        var text = await CheckAsync(nameof(AchReturn), note, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.AchReturns.SingleOrDefaultAsync(r => r.AchReturnId == id, ct) ?? throw new ValidationException("This return isn't on file.");
        if (row.ResolvedDate is not null) throw new ValidationException("This return was already marked handled.");
        db.Entry(row).Property(r => r.RowVersion).OriginalValue = rowVersion;
        (row.ResolvedDate, row.ResolvedByUserId, row.ResolutionNote) = (business.Today, currentUser.UserId, text);
        using (allowances.Allow(AllowedWithResolution)) await EntityEditing.SaveAsync(db, ct);
    }

    public async Task ResolveEntryAsync(int id, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        var text = await CheckAsync(nameof(AchEntry), note, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.AchEntries.SingleOrDefaultAsync(e => e.AchEntryId == id, ct) ?? throw new ValidationException("This debit isn't on file.");
        if (row.ResolvedDate is not null) throw new ValidationException("This debit was already marked handled.");
        db.Entry(row).Property(e => e.RowVersion).OriginalValue = rowVersion;
        (row.ResolvedDate, row.ResolvedByUserId, row.ResolutionNote) = (business.Today, currentUser.UserId, text);
        using (allowances.Allow(AllowedWithResolution)) await EntityEditing.SaveAsync(db, ct);
    }

    public async Task ResolveFileAsync(int id, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        var text = await CheckAsync(nameof(AchFile), note, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.AchFiles.SingleOrDefaultAsync(f => f.AchFileId == id, ct) ?? throw new ValidationException("This file isn't on file.");
        if (row.ResolvedDate is not null) throw new ValidationException("This file was already marked handled.");
        db.Entry(row).Property(f => f.RowVersion).OriginalValue = rowVersion;
        (row.ResolvedDate, row.ResolvedByUserId, row.ResolutionNote) = (business.Today, currentUser.UserId, text);
        using (allowances.Allow(AllowedWithResolution)) await EntityEditing.SaveAsync(db, ct);
    }
}
