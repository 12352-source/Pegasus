using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

public sealed record AchLoadResult(string FileName, int AchFileId, bool DuplicateFile, string? Refused, int Returns, int Reversed, int Noted, int Unmatched, int Review, int Duplicates,
    int Notices, IReadOnlyList<string> Notes)
{
    public bool NeedsAttention => Refused is not null || Unmatched > 0 || Review > 0;
}

/// <summary>
/// Loads the bank's return file (docs/02-data-model.md, "ACH files: origination, returns and notifications of change", R-112 – R-115). Each returned entry is matched
/// by its original trace number to the debit Pegasus sent; the payment is reversed (never deleted) with the reason Returned and the bank's return code; the
/// return rule says what else happens; the returned payment fee is charged when the rule and the program allow it. A repeated return is applied once.
/// A notification of change never touches a payment: it waits for staff to apply or reject it. Runs as SYSTEM from the pickup job, or as staff on the ACH Files page.
/// </summary>
public class AchReturnService(IDbContextFactory<SlsDbContext> dbFactory, ISensitiveDataProtector protector, BusinessClock business, PaymentService payments, BillingGroupService groups,
    LoanService loans, IFieldPermissionService permissions, ICurrentUser currentUser, SaveAllowances allowances)
{
    public const int MaxReasonLength = 500;
    /// <summary>What loading a file writes, allowed for the save whoever loads it: the rows are made by the loader, never typed in (the loader's own checks and the permissions of what it reverses still apply).</summary>
    internal static readonly FieldKey[] LoadKeys =
    [
        new(nameof(AchFile), FieldCatalog.CreateField), new(nameof(AchReturn), FieldCatalog.CreateField), new(nameof(AchNotificationOfChange), FieldCatalog.CreateField),
        new(nameof(AchEntry), nameof(AchEntry.Status)),
    ];

    private static readonly FieldKey[] ReviewKeys =
    [
        new(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.ReviewedByUserId)), new(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.ReviewedDate)),
        new(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.ReviewNote)),
    ];


    // ---- loading a file ----

    public async Task<AchLoadResult> LoadAsync(string fileName, byte[] content, CancellationToken ct = default)
    {
        using (allowances.Allow(LoadKeys))
            return await LoadCoreAsync(fileName, content, ct);
    }

    private async Task<AchLoadResult> LoadCoreAsync(string fileName, byte[] content, CancellationToken ct)
    {
        if (content.Length == 0) throw new ValidationException("The file is empty.");
        var text = Encoding.ASCII.GetString(content);
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var parsed = NachaReturnFile.Parse(text);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var lenderId = await FindLenderAsync(db, parsed, ct) ?? throw new ValidationException(
            "No lender matches this file: its company ID and originating DFI ID aren't any lender's, and none of its trace numbers is one Pegasus built.");
        if (await db.AchFiles.AsNoTracking().FirstOrDefaultAsync(f => f.LenderId == lenderId && f.Direction == AchFileDirections.Return && f.ContentHash == hash, ct) is { } already)
            return new AchLoadResult(fileName, already.AchFileId, true, null, 0, 0, 0, 0, 0, 0, 0, [$"This file was already loaded as file {already.AchFileId}; nothing was applied again."]);

        var file = new AchFile
        {
            LenderId = lenderId, Direction = AchFileDirections.Return, FileName = fileName.Length > 100 ? fileName[^100..] : fileName, EntryCount = parsed.Returns.Count + parsed.Changes.Count,
            TotalDebit = parsed.Returns.Sum(r => r.Amount), ContentHash = hash, Content = protector.Protect(text), Status = AchFileStatuses.Loaded,
        };
        if (!parsed.IsValid)
        {
            file.Status = AchFileStatuses.Rejected;
            var problem = string.Join(" ", parsed.Problems.Take(5));
            file.Problem = problem.Length > 500 ? problem[..500] : problem;
            db.AchFiles.Add(file);
            await db.SaveChangesAsync(ct);
            return new AchLoadResult(fileName, file.AchFileId, false, file.Problem, 0, 0, 0, 0, 0, 0, 0, [.. parsed.Problems.Take(10)]);
        }
        db.AchFiles.Add(file);
        await db.SaveChangesAsync(ct);

        int reversed = 0, noted = 0, unmatched = 0, review = 0, duplicates = 0;
        var notes = new List<string>();
        foreach (var item in parsed.Returns)
        {
            var outcome = await ApplyReturnAsync(file.AchFileId, item, ct);
            switch (outcome.Disposition)
            {
                case AchReturnDispositions.Reversed: reversed++; break;
                case AchReturnDispositions.Noted: noted++; break;
                case AchReturnDispositions.Unmatched: unmatched++; break;
                case AchReturnDispositions.Review: review++; break;
                default: duplicates++; break;
            }
            if (outcome.Note is not null) notes.Add(outcome.Note);
        }
        var notices = 0;
        foreach (var change in parsed.Changes)
            if (await RecordChangeAsync(file.AchFileId, change, ct)) notices++; else duplicates++;
        return new AchLoadResult(fileName, file.AchFileId, false, null, parsed.Returns.Count, reversed, noted, unmatched, review, duplicates, notices, notes);
    }

    private async Task<int?> FindLenderAsync(SlsDbContext db, AchReturnFileContents parsed, CancellationToken ct)
    {
        if (parsed.CompanyId is { Length: > 0 } company && parsed.OriginatingDfiId is { Length: > 0 } odfi)
        {
            var ids = await db.Lenders.AsNoTracking().Where(l => l.AchCompanyId == company && l.AchOriginatingDfiId == odfi).Select(l => l.LenderId).ToListAsync(ct);
            if (ids.Count == 1) return ids[0];
        }
        var traces = parsed.Returns.Select(r => r.OriginalTraceNumber).Concat(parsed.Changes.Select(c => c.OriginalTraceNumber)).Take(20).ToList();
        var byTrace = await db.AchEntries.AsNoTracking().Where(e => traces.Contains(e.TraceNumber)).Select(e => e.AchFile.LenderId).Distinct().ToListAsync(ct);
        return byTrace.Count == 1 ? byTrace[0] : null;
    }

    private sealed record Outcome(string Disposition, string? Note);

    private static string KeyOf(params string[] parts) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))).ToLowerInvariant();

    private async Task<Outcome> ApplyReturnAsync(int fileId, AchReturnItem item, CancellationToken ct)
    {
        var key = KeyOf(item.ReturnTraceNumber, item.OriginalTraceNumber, item.ReasonCode, item.Amount.ToString("0.00", CultureInfo.InvariantCulture));
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.AchReturns.AnyAsync(r => r.DuplicateKey == key, ct))
            return new Outcome(AchReturnDispositions.Duplicate, $"Return {item.ReasonCode} of trace {item.OriginalTraceNumber} was already applied; skipped.");

        var entry = await db.AchEntries.Include(e => e.AchFile).FirstOrDefaultAsync(e => e.TraceNumber == item.OriginalTraceNumber, ct);
        var rule = await db.AchReturnRules.AsNoTracking().FirstOrDefaultAsync(r => r.ReasonCode == item.ReasonCode && r.IsActive, ct)
            ?? new AchReturnRule { ReasonCode = item.ReasonCode, Action = AchReturnActions.Review, Description = "Not in the return rules table" };

        var record = new AchReturn
        {
            AchFileId = fileId, AchEntryId = entry?.AchEntryId, OriginalTraceNumber = item.OriginalTraceNumber, ReturnTraceNumber = item.ReturnTraceNumber, ReasonCode = item.ReasonCode,
            Amount = item.Amount, AddendaInformation = item.AddendaInformation, DateOfDeath = item.DateOfDeath, RawRecords = protector.Protect(item.RawRecords), DuplicateKey = key,
            ReturnRuleAction = rule.Action, ProcessedAtUtc = DateTime.UtcNow,
        };
        db.AchReturns.Add(record);

        if (entry is null)
        {
            record.Disposition = AchReturnDispositions.Unmatched;
            record.Problem = "No debit Pegasus built has this trace number.";
            await db.SaveChangesAsync(ct);
            return new Outcome(record.Disposition, $"Return {item.ReasonCode} of trace {item.OriginalTraceNumber}: no matching debit.");
        }
        if (entry.Status == AchEntryStatuses.Returned)
        {
            record.Disposition = AchReturnDispositions.Duplicate;
            record.Problem = "This debit was already returned.";
            await db.SaveChangesAsync(ct);
            return new Outcome(record.Disposition, $"Trace {item.OriginalTraceNumber} was already returned; skipped.");
        }
        if (item.Amount != entry.Amount)
        {
            record.Disposition = AchReturnDispositions.Review;
            record.Problem = $"The bank returned {item.Amount:C} but the debit was {entry.Amount:C}; nothing was reversed.";
            await db.SaveChangesAsync(ct);
            return new Outcome(record.Disposition, $"Trace {item.OriginalTraceNumber}: {record.Problem}");
        }

        if (entry.IsPrenote)
        {
            // A prenote has no payment. Whatever the code, the account failed its test (Q-167 a, answered 2026-11-23): the group leaves ACH, so no debit is sent,
            // and the return is listed for staff, who fix the bank details and sign the borrower up again (which prenotes the new details).
            entry.Status = AchEntryStatuses.Returned;
            record.Disposition = AchReturnDispositions.Review;
            record.ReturnRuleAction = AchReturnActions.StopAch;
            record.Problem = "The bank returned the test entry (prenote), so the account was taken off ACH. Fix the bank details, then sign the borrower up again.";
            try { await LeaveAchAsync(db, entry, ct); }
            catch (ValidationException ex) { record.Problem += " " + ex.Message; }
            if (record.Problem.Length > 300) record.Problem = record.Problem[..300];
            await db.SaveChangesAsync(ct);
            return new Outcome(record.Disposition, $"Trace {item.OriginalTraceNumber}: {record.Problem}");
        }

        string? problem = null;
        try
        {
            if (entry.Status == AchEntryStatuses.Posted) await ReverseAsync(db, entry, rule, item.ReasonCode, ct);
            else if (entry.Status == AchEntryStatuses.Built) record.Problem = "The debit had not been posted, so there was no payment to reverse.";
            else problem = "The debit's posting had a problem earlier, so no payment was reversed.";
        }
        catch (Exception ex) when (ex is ValidationException or FieldPermissionException)
        {
            problem = ex.Message; // e.g. staff already reversed it by hand
        }
        record.Disposition = problem is not null ? AchReturnDispositions.Review
            : entry.Status == AchEntryStatuses.Posted ? AchReturnDispositions.Reversed : AchReturnDispositions.Noted;
        if (problem is not null) record.Problem = problem.Length > 300 ? problem[..300] : problem;
        entry.Status = AchEntryStatuses.Returned;

        // What the rule says to do next: leave ACH (and put the rate discount back), and list the return for staff.
        if (rule.Action is AchReturnActions.StopAch or AchReturnActions.Review)
        {
            try { await LeaveAchAsync(db, entry, ct); }
            catch (ValidationException ex) { record.Problem = (record.Problem is null ? "" : record.Problem + " ") + ex.Message; }
        }
        if (rule.Action == AchReturnActions.Review && record.Disposition != AchReturnDispositions.Duplicate) record.Disposition = AchReturnDispositions.Review;
        await db.SaveChangesAsync(ct);
        return new Outcome(record.Disposition, record.Problem is null ? null : $"Trace {item.OriginalTraceNumber}: {record.Problem}");
    }

    /// <summary>Reverses the payment (or group payment) the debit became, as Returned with the bank's code, charging the fee when the rule and the program say so.</summary>
    private async Task ReverseAsync(SlsDbContext db, AchEntry entry, AchReturnRule rule, string code, CancellationToken ct)
    {
        if (entry.GroupPaymentId is { } groupPaymentId)
        {
            var groupPayment = await db.GroupPayments.AsNoTracking().SingleAsync(g => g.GroupPaymentId == groupPaymentId, ct);
            var fee = rule.ChargeReturnedFee && (await groups.ReturnedFeeOfferAsync(groupPaymentId, ct)).Fee > 0m;
            await groups.ReversePaymentAsync(groupPaymentId, groupPayment.RowVersion, ReversalReasons.Returned, fee, code, ct);
        }
        else if (entry.PaymentId is { } paymentId)
        {
            var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId, ct);
            var fee = rule.ChargeReturnedFee && await payments.ReturnedFeeOfferAsync(payment.LoanId, ct) > 0m;
            await payments.ReverseAsync(paymentId, payment.RowVersion, ReversalReasons.Returned, fee, code, ct);
        }
    }

    private async Task LeaveAchAsync(SlsDbContext db, AchEntry entry, CancellationToken ct)
    {
        if (entry.BillingGroupId is { } groupId)
        {
            var group = await db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == groupId, ct);
            if (group.PaymentMethod == PaymentMethods.Ach) await groups.LeaveAchAsync(groupId, group.RowVersion, ct);
        }
        else if (entry.LoanId is { } loanId)
        {
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId, ct);
            if (loan.PaymentMethod == PaymentMethods.Ach) await loans.LeaveAchAsync(loanId, loan.RowVersion, ct);
        }
    }

    // ---- notifications of change ----

    private async Task<bool> RecordChangeAsync(int fileId, AchChangeItem item, CancellationToken ct)
    {
        var key = KeyOf("NOC", item.NoticeTraceNumber, item.OriginalTraceNumber, item.ChangeCode, item.CorrectedData);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.AchNotifications.AnyAsync(n => n.DuplicateKey == key, ct)) return false;
        var entryId = await db.AchEntries.AsNoTracking().Where(e => e.TraceNumber == item.OriginalTraceNumber).Select(e => (int?)e.AchEntryId).FirstOrDefaultAsync(ct);
        db.AchNotifications.Add(new AchNotificationOfChange
        {
            AchFileId = fileId, AchEntryId = entryId, OriginalTraceNumber = item.OriginalTraceNumber, NoticeTraceNumber = item.NoticeTraceNumber, ChangeCode = item.ChangeCode,
            CorrectedData = protector.Protect(item.CorrectedData), RawRecords = protector.Protect(item.RawRecords), DuplicateKey = key, Status = AchNotificationStatuses.Pending,
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The change codes Pegasus can apply by itself: C01 account number, C02 routing number, C03 both, C05 account type (checking or savings).</summary>
    public static readonly string[] SupportedChangeCodes = ["C01", "C02", "C03", "C05"];

    /// <summary>
    /// Applies a notification: the loan's or billing group's bank details change, with the old and new values in the audit history (never shown in full).
    /// Needs Ach Notification Of Change › Status = U, and the permissions to change the bank details (R-114, Q-164).
    /// </summary>
    public async Task ApplyNotificationAsync(int notificationId, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.Status)))
            throw new FieldPermissionException(["apply notifications of change (Ach Notification Of Change › Status)"]);
        var text = note?.Trim();
        if (text is { Length: > MaxReasonLength }) throw new ValidationException($"The note can be at most {MaxReasonLength} characters.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var notice = await db.AchNotifications.SingleOrDefaultAsync(n => n.AchNotificationId == notificationId, ct) ?? throw new ValidationException("This notification isn't on file.");
        if (notice.Status != AchNotificationStatuses.Pending) throw new ValidationException($"This notification was already {notice.Status.ToLowerInvariant()}.");
        db.Entry(notice).Property(n => n.RowVersion).OriginalValue = rowVersion;
        if (!SupportedChangeCodes.Contains(notice.ChangeCode))
            throw new ValidationException($"Pegasus doesn't apply change code {notice.ChangeCode}. Update the bank details by hand if it is right, then reject this notification with a note.");
        var entry = notice.AchEntryId is { } entryId ? await db.AchEntries.AsNoTracking().SingleAsync(e => e.AchEntryId == entryId, ct)
            : throw new ValidationException("No debit Pegasus built matches this notification, so there is nothing to update.");

        var data = protector.Unprotect(notice.CorrectedData);
        string routing, account, type;
        var groupId = entry.BillingGroupId;
        BillingGroup? group = null;
        Loan? loan = null;
        byte[] rv;
        if (groupId is { } g)
        {
            group = await db.BillingGroups.AsNoTracking().SingleAsync(x => x.BillingGroupId == g, ct);
            (routing, account, type, rv) = (group.AchRoutingNumber ?? "", group.AchAccountNumber is { Length: > 0 } a ? protector.Unprotect(a) : "", group.AchAccountType, group.RowVersion);
            if (group.PaymentMethod != PaymentMethods.Ach) throw new ValidationException("This billing group is no longer on ACH.");
        }
        else
        {
            loan = await db.Loans.AsNoTracking().SingleAsync(x => x.LoanId == entry.LoanId, ct);
            (routing, account, type, rv) = (loan.AchRoutingNumber ?? "", loan.AchAccountNumber is { Length: > 0 } a ? protector.Unprotect(a) : "", loan.AchAccountType, loan.RowVersion);
            if (loan.PaymentMethod != PaymentMethods.Ach) throw new ValidationException("This loan is no longer on ACH.");
        }
        switch (notice.ChangeCode)
        {
            case "C01": account = data.Trim(); break;
            case "C02": routing = data.Length >= 9 ? data[..9] : data.Trim(); break;
            case "C03": routing = data.Length >= 9 ? data[..9] : data.Trim(); account = data.Length > 9 ? data[9..].Trim() : account; break;
            case "C05": type = data.Trim().StartsWith('3') ? BankAccountTypes.Savings : BankAccountTypes.Checking; break;
        }

        // The same checked path the pages use, so the rules, the audit history and the permissions are the same (and never shown in full).
        if (group is not null) await groups.SignUpAchAsync(group.BillingGroupId, rv, routing, account, type, ct);
        else await loans.SignUpAchAsync(loan!.LoanId, rv, routing, account, type, ct);

        await using var db2 = await dbFactory.CreateDbContextAsync(ct);
        var again = await db2.AchNotifications.SingleAsync(n => n.AchNotificationId == notificationId, ct);
        db2.Entry(again).Property(n => n.RowVersion).OriginalValue = rowVersion;
        (again.Status, again.ReviewedByUserId, again.ReviewedDate, again.ReviewNote) = (AchNotificationStatuses.Applied, currentUser.UserId, business.Today, text);
        using (allowances.Allow(ReviewKeys))
            await db2.SaveChangesAsync(ct);
    }

    public async Task RejectNotificationAsync(int notificationId, byte[] rowVersion, string? note, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanUpdate(nameof(AchNotificationOfChange), nameof(AchNotificationOfChange.Status)))
            throw new FieldPermissionException(["reject notifications of change (Ach Notification Of Change › Status)"]);
        var text = note?.Trim() ?? "";
        if (text.Length == 0) throw new ValidationException("Enter why the notification is rejected.");
        if (text.Length > MaxReasonLength) throw new ValidationException($"The note can be at most {MaxReasonLength} characters.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var notice = await db.AchNotifications.SingleOrDefaultAsync(n => n.AchNotificationId == notificationId, ct) ?? throw new ValidationException("This notification isn't on file.");
        if (notice.Status != AchNotificationStatuses.Pending) throw new ValidationException($"This notification was already {notice.Status.ToLowerInvariant()}.");
        db.Entry(notice).Property(n => n.RowVersion).OriginalValue = rowVersion;
        (notice.Status, notice.ReviewedByUserId, notice.ReviewedDate, notice.ReviewNote) = (AchNotificationStatuses.Rejected, currentUser.UserId, business.Today, text);
        using (allowances.Allow(ReviewKeys))
            await db.SaveChangesAsync(ct);
    }
}
