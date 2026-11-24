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

/// <summary>A returned debit whose return rule allows another try (R01, R09 and the like), or that staff already asked to have tried again.</summary>
public sealed record AchRetryRow(int AchEntryId, byte[] RowVersion, string LenderCode, string For, string TraceNumber, decimal Amount, string ReasonCode, string ReasonText, DateOnly Returned,
    int AttemptsLeft, DateOnly? RequestedDate, string? RequestNote, string? Problem, int AgeDays);

/// <summary>A bank's correction for future debits, waiting for staff.</summary>
public sealed record AchNoticeRow(int AchNotificationId, byte[] RowVersion, string LenderCode, string ChangeCode, string ChangeText, bool CanApply, string For, string OriginalTraceNumber, int AgeDays, bool Aged);

public sealed record AchExceptionList(IReadOnlyList<AchReturnException> Returns, IReadOnlyList<AchEntryException> Entries, IReadOnlyList<AchFileException> Files, IReadOnlyList<AchNoticeRow> Notices,
    IReadOnlyList<AchRetryRow> Retries, bool CanRetry,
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
public class AchExceptionService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, SaveAllowances allowances, ICurrentUser currentUser, BusinessClock business,
    AchOriginationService origination)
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

    public async Task<AchExceptionList> ListAsync(DateOnly? asOf = null, CancellationToken ct = default)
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

        var retries = await RetriesAsync(db, asOf ?? business.Today, ct);

        return new AchExceptionList(
            [.. returns.Select(r => new AchReturnException(r.AchReturnId, r.RowVersion, r.LenderCode, r.ReasonCode, rules.GetValueOrDefault(r.ReasonCode) ?? "Not in the return rules table", r.Disposition,
                r.AchEntryId is { } id ? labels.GetValueOrDefault(id) ?? "" : "no matching debit", r.Amount, r.OriginalTraceNumber, r.Problem, r.ReturnRuleAction ?? "", Age(r.CreatedAtUtc), DateOnly.FromDateTime(business.ToBusinessTime(r.CreatedAtUtc)), IsAged(r.CreatedAtUtc)))],
            [.. problemEntries.Select(e => new AchEntryException(e.AchEntryId, e.RowVersion, e.AchFile.Lender.LenderCode, labels.GetValueOrDefault(e.AchEntryId) ?? "", e.TraceNumber, e.Amount, e.AchFile.EffectiveEntryDate, e.Problem, Age(e.CreatedAtUtc), IsAged(e.CreatedAtUtc)))],
            [.. files.Select(f => new AchFileException(f.AchFileId, f.RowVersion, f.LenderCode, f.Direction, f.FileName, f.Problem, Age(f.CreatedAtUtc), IsAged(f.CreatedAtUtc)))],
            [.. notices.Select(n => new AchNoticeRow(n.AchNotificationId, n.RowVersion, n.LenderCode, n.ChangeCode, ChangeTexts.GetValueOrDefault(n.ChangeCode) ?? "A change", AchReturnService.SupportedChangeCodes.Contains(n.ChangeCode),
                n.AchEntryId is { } id ? labels.GetValueOrDefault(id) ?? "" : "no matching debit", n.OriginalTraceNumber, Age(n.CreatedAtUtc), IsAged(n.CreatedAtUtc)))],
            retries, set.CanUpdate(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate)),
            set.CanUpdate(nameof(AchReturn), nameof(AchReturn.ResolvedDate)), set.CanUpdate(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.Status)));
    }

    // ---- retrying a returned debit (Q-163; decided 2026-11-23) ----

    private static readonly FieldKey[] RetryKeys =
    [
        new(nameof(AchEntry), nameof(AchEntry.RetryRequestedByUserId)), new(nameof(AchEntry), nameof(AchEntry.RetryNote)), new(nameof(AchEntry), nameof(AchEntry.RetryProblem)),
    ];

    private sealed record RetryCheck(string? Problem, int Left, AchReturn? Return, AchReturnRule? Rule);

    /// <summary>
    /// Whether a returned debit may be tried again: its return rule says Retry, the rule's Retries (never more than 2, Nacha) aren't used up, it wasn't retried already,
    /// it is within 180 days of the original, and the borrower is still on ACH.
    /// </summary>
    private async Task<RetryCheck> CheckRetryAsync(SlsDbContext db, AchEntry entry, DateOnly today, CancellationToken ct)
    {
        if (entry.Status != AchEntryStatuses.Returned || entry.IsPrenote) return new("Only a returned debit can be tried again.", 0, null, null);
        var ret = await db.AchReturns.AsNoTracking().Where(r => r.AchEntryId == entry.AchEntryId).OrderByDescending(r => r.AchReturnId).FirstOrDefaultAsync(ct);
        if (ret is null) return new("No bank return is on file for this debit.", 0, null, null);
        var rule = await db.AchReturnRules.AsNoTracking().FirstOrDefaultAsync(r => r.ReasonCode == ret.ReasonCode && r.IsActive, ct);
        if (rule is null || rule.Action != AchReturnActions.Retry) return new($"The return rule for {ret.ReasonCode} doesn't allow a retry.", 0, ret, rule);
        if (ret.Disposition is not (AchReturnDispositions.Reversed or AchReturnDispositions.Noted)) return new("This return needs review before the debit can be tried again.", 0, ret, rule);
        if (await db.AchEntries.AnyAsync(r => r.RetryOfAchEntryId == entry.AchEntryId, ct)) return new("This debit was already tried again.", 0, ret, rule);

        var depth = 0;
        for (var parent = entry.RetryOfAchEntryId; parent is { } id && depth < 10; depth++)
            parent = await db.AchEntries.AsNoTracking().Where(e => e.AchEntryId == id).Select(e => e.RetryOfAchEntryId).SingleOrDefaultAsync(ct);
        var left = Math.Min((int)(rule.MaxRetries ?? 0), AchRetryRules.MaxRetries) - depth;
        if (left <= 0) return new($"This debit has been tried again as often as the rule for {ret.ReasonCode} allows.", 0, ret, rule);

        var effective = entry.AchFile?.EffectiveEntryDate ?? await db.AchFiles.AsNoTracking().Where(f => f.AchFileId == entry.AchFileId).Select(f => f.EffectiveEntryDate).SingleAsync(ct);
        if (effective is { } e && today > e.AddDays(AchRetryRules.MaxDaysAfterOriginal)) return new($"It is more than {AchRetryRules.MaxDaysAfterOriginal} days since the original debit.", 0, ret, rule);
        // A debit is for a billing group, or (a loan with no group) for the loan itself.
        var onAch = entry.BillingGroupId is { } groupId
            ? await db.BillingGroups.AsNoTracking().AnyAsync(g => g.BillingGroupId == groupId && g.PaymentMethod == PaymentMethods.Ach, ct)
            : entry.LoanId is { } loanId && await db.Loans.AsNoTracking().AnyAsync(l => l.LoanId == loanId && l.PaymentMethod == PaymentMethods.Ach, ct);
        if (!onAch) return new("The borrower is no longer on ACH.", 0, ret, rule);
        return new(null, left, ret, rule);
    }

    private async Task<List<AchRetryRow>> RetriesAsync(SlsDbContext db, DateOnly today, CancellationToken ct)
    {
        var since = today.AddDays(-AchRetryRules.MaxDaysAfterOriginal);
        var entries = await db.AchEntries.AsNoTracking().Include(e => e.AchFile).ThenInclude(f => f.Lender)
            .Where(e => e.Status == AchEntryStatuses.Returned && !e.IsPrenote && e.AchFile.EffectiveEntryDate >= since && !db.AchEntries.Any(r => r.RetryOfAchEntryId == e.AchEntryId))
            .OrderBy(e => e.AchEntryId).Take(300).ToListAsync(ct);
        var labels = await AchFileService.LabelsAsync(db, entries, ct);
        var rows = new List<AchRetryRow>();
        foreach (var e in entries)
        {
            var check = await CheckRetryAsync(db, e, today, ct);
            if (check.Problem is not null && e.RetryRequestedDate is null && e.RetryProblem is null) continue; // not retryable, and nothing to tell staff
            var code = check.Return?.ReasonCode ?? "";
            rows.Add(new AchRetryRow(e.AchEntryId, e.RowVersion, e.AchFile.Lender.LenderCode, labels.GetValueOrDefault(e.AchEntryId) ?? "", e.TraceNumber, e.Amount, code,
                check.Rule?.Description ?? "", DateOnly.FromDateTime(business.ToBusinessTime(check.Return?.CreatedAtUtc ?? e.CreatedAtUtc)), check.Left, e.RetryRequestedDate, e.RetryNote, e.RetryProblem,
                Age(check.Return?.CreatedAtUtc ?? e.CreatedAtUtc)));
        }
        return rows;
    }

    /// <summary>
    /// Asks for a returned debit to be tried again: the nightly job puts it in the next file (the same amount, in a batch described RETRY PYMT) and posts it on its day.
    /// Needs Ach Entry › Retry Requested Date = U. Refused when the return rule doesn't allow it, the retries are used up, or the borrower now owes less than the debit.
    /// </summary>
    public async Task RequestRetryAsync(int entryId, byte[] rowVersion, string? note, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate))) throw new FieldPermissionException(["ask for ACH retries (Ach Entry › Retry Requested Date)"]);
        var text = note?.Trim();
        if (text is { Length: > MaxNoteLength }) throw new ValidationException($"The note can be at most {MaxNoteLength} characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entry = await db.AchEntries.Include(e => e.AchFile).SingleOrDefaultAsync(e => e.AchEntryId == entryId, ct) ?? throw new ValidationException("This debit isn't on file.");
        db.Entry(entry).Property(e => e.RowVersion).OriginalValue = rowVersion;
        if (entry.RetryRequestedDate is not null) throw new ValidationException("A retry was already asked for. It goes in the next file.");
        var today = asOf ?? business.Today;
        if ((await CheckRetryAsync(db, entry, today, ct)).Problem is { } problem) throw new ValidationException(problem);

        var effective = BankingDays.NextAfter(today);
        var (groupOfDebit, loanOfDebit) = (entry.BillingGroupId, entry.LoanId);
        var loanIds = await db.Loans.AsNoTracking()
            .Where(l => l.LoanStatus == LoanStatuses.Active && (groupOfDebit != null ? l.BillingGroupId == groupOfDebit : l.LoanId == loanOfDebit))
            .Select(l => l.LoanId).ToListAsync(ct);
        var owed = await origination.OwedAsync(loanIds, effective, ct) ?? 0m;
        if (owed < entry.Amount)
            throw new ValidationException($"The borrower now owes {owed:C}, less than the returned debit of {entry.Amount:C}. A retry must be for the same amount, so it can't be sent.");

        (entry.RetryRequestedDate, entry.RetryRequestedByUserId, entry.RetryNote, entry.RetryProblem) = (today, currentUser.UserId, text is { Length: > 0 } ? text : null, null);
        using (allowances.Allow(RetryKeys)) await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Takes back a retry request that the nightly job hasn't built yet.</summary>
    public async Task CancelRetryAsync(int entryId, byte[] rowVersion, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate))) throw new FieldPermissionException(["cancel ACH retries (Ach Entry › Retry Requested Date)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entry = await db.AchEntries.SingleOrDefaultAsync(e => e.AchEntryId == entryId, ct) ?? throw new ValidationException("This debit isn't on file.");
        db.Entry(entry).Property(e => e.RowVersion).OriginalValue = rowVersion;
        if (entry.RetryRequestedDate is null) throw new ValidationException("No retry was asked for.");
        if (await db.AchEntries.AnyAsync(r => r.RetryOfAchEntryId == entryId, ct)) throw new ValidationException("The retry is already in a file and can't be taken back.");
        (entry.RetryRequestedDate, entry.RetryRequestedByUserId, entry.RetryNote) = (null, null, null);
        using (allowances.Allow(RetryKeys)) await EntityEditing.SaveAsync(db, ct);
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
