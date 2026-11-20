using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

public sealed record AchLenderChoice(int LenderId, string LenderCode, string LenderName);

public sealed record AchFileRow(int AchFileId, string LenderCode, string Direction, string FileName, DateOnly? EffectiveEntryDate, int EntryCount, decimal TotalDebit, string Status,
    string? Problem, DateTime CreatedBusinessTime, bool Resolved);

public sealed record AchEntryRow(int AchEntryId, string For, string TraceNumber, string EntryClass, string TransactionCode, decimal Amount, string Status, string? Problem, bool Resolved);

public sealed record AchFileDetail(AchFileRow File, bool CanDownload, IReadOnlyList<AchEntryRow> Entries, int Returns, int Reversed, int Unmatched, int ForReview, int Notices);

/// <summary>
/// The ACH Files page (docs/02-data-model.md, "ACH files", R-109 – R-116): the debit files built and the bank files loaded, each file's entries, downloading a built file,
/// and loading a return file by hand (the same code the pickup job uses). Bank account numbers are never shown: an entry names its loan or group and its trace number.
/// </summary>
public class AchFileService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector, BusinessClock business,
    AchReturnService returns, SaveAllowances allowances)
{
    public const int PageSize = 100;

    private async Task<PermissionSet> RequireViewAsync(CancellationToken ct)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        if (!set.CanViewPage(FieldCatalog.AchFilesPage)) throw new FieldPermissionException(["see ACH files"]);
        return set;
    }

    public async Task<List<AchLenderChoice>> LendersAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode).Select(l => new AchLenderChoice(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    public async Task<List<AchFileRow>> ListAsync(int? lenderId, string? direction, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.AchFiles.AsNoTracking().AsQueryable();
        if (lenderId is { } l) query = query.Where(f => f.LenderId == l);
        if (direction is AchFileDirections.Origination or AchFileDirections.Return) query = query.Where(f => f.Direction == direction);
        var rows = await query.OrderByDescending(f => f.AchFileId).Take(PageSize)
            .Select(f => new { f.AchFileId, f.Lender.LenderCode, f.Direction, f.FileName, f.EffectiveEntryDate, f.EntryCount, f.TotalDebit, f.Status, f.Problem, f.CreatedAtUtc, f.ResolvedDate }).ToListAsync(ct);
        return [.. rows.Select(r => new AchFileRow(r.AchFileId, r.LenderCode, r.Direction, r.FileName, r.EffectiveEntryDate, r.EntryCount, r.TotalDebit, r.Status, r.Problem,
            business.ToBusinessTime(r.CreatedAtUtc), r.ResolvedDate is not null))];
    }

    public async Task<AchFileDetail?> GetAsync(int fileId, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var f = await db.AchFiles.AsNoTracking().Where(x => x.AchFileId == fileId)
            .Select(x => new { x.AchFileId, x.Lender.LenderCode, x.Direction, x.FileName, x.EffectiveEntryDate, x.EntryCount, x.TotalDebit, x.Status, x.Problem, x.CreatedAtUtc, x.ResolvedDate })
            .SingleOrDefaultAsync(ct);
        if (f is null) return null;
        var row = new AchFileRow(f.AchFileId, f.LenderCode, f.Direction, f.FileName, f.EffectiveEntryDate, f.EntryCount, f.TotalDebit, f.Status, f.Problem, business.ToBusinessTime(f.CreatedAtUtc), f.ResolvedDate is not null);
        var canDownload = set.CanView(nameof(AchFile), nameof(AchFile.Content));

        if (f.Direction == AchFileDirections.Return)
        {
            var dispositions = await db.AchReturns.AsNoTracking().Where(r => r.AchFileId == fileId).GroupBy(r => r.Disposition).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int Count(string d) => dispositions.Where(x => x.Key == d).Sum(x => x.N);
            var notices = await db.AchNotifications.AsNoTracking().CountAsync(n => n.AchFileId == fileId, ct);
            return new AchFileDetail(row, canDownload, [], dispositions.Sum(x => x.N), Count(AchReturnDispositions.Reversed), Count(AchReturnDispositions.Unmatched), Count(AchReturnDispositions.Review), notices);
        }

        var entries = await db.AchEntries.AsNoTracking().Where(e => e.AchFileId == fileId).OrderBy(e => e.AchEntryId).ToListAsync(ct);
        var labels = await LabelsAsync(db, entries, ct);
        return new AchFileDetail(row, canDownload,
            [.. entries.Select(e => new AchEntryRow(e.AchEntryId, labels.GetValueOrDefault(e.AchEntryId) ?? "", e.TraceNumber, e.EntryClass, e.TransactionCode, e.Amount, e.Status, e.Problem, e.ResolvedDate is not null))],
            0, 0, 0, 0, 0);
    }

    /// <summary>"Loan 00000588" or "Group 51 of account 0000000018": what an entry debits, without any bank number.</summary>
    internal static async Task<Dictionary<int, string>> LabelsAsync(SlsDbContext db, IReadOnlyCollection<AchEntry> entries, CancellationToken ct)
    {
        var loanIds = entries.Where(e => e.LoanId != null).Select(e => e.LoanId!.Value).Distinct().ToList();
        var groupIds = entries.Where(e => e.BillingGroupId != null).Select(e => e.BillingGroupId!.Value).Distinct().ToList();
        var loanNumbers = await db.Loans.AsNoTracking().Where(l => loanIds.Contains(l.LoanId)).ToDictionaryAsync(l => l.LoanId, l => l.LoanNumber, ct);
        var groups = await db.BillingGroups.AsNoTracking().Where(g => groupIds.Contains(g.BillingGroupId)).Select(g => new { g.BillingGroupId, g.GroupNumber, g.Person.AccountNumber }).ToListAsync(ct);
        var groupLabels = groups.ToDictionary(g => g.BillingGroupId, g => $"Group {g.GroupNumber} of account {g.AccountNumber}");
        return entries.ToDictionary(e => e.AchEntryId, e => e.BillingGroupId is { } g ? groupLabels.GetValueOrDefault(g) ?? $"Group {g}" : $"Loan {(e.LoanId is { } l ? loanNumbers.GetValueOrDefault(l) ?? l.ToString() : "")}");
    }

    /// <summary>
    /// The exact bytes of a file, for the person who may see bank data (Ach File › Content). The first download of a built file marks it DOWNLOADED.
    /// A built file also sits in the outbound folder: this is for a copy, or when the folder write failed.
    /// </summary>
    public async Task<(string FileName, byte[] Content)> DownloadAsync(int fileId, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        if (!set.CanView(nameof(AchFile), nameof(AchFile.Content))) throw new FieldPermissionException(["download ACH files (Ach File › Content)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var file = await db.AchFiles.SingleOrDefaultAsync(f => f.AchFileId == fileId, ct) ?? throw new ValidationException("This file isn't on file.");
        var text = protector.Unprotect(file.Content);
        if (file.Direction == AchFileDirections.Origination && file.Status == AchFileStatuses.Built)
        {
            file.Status = AchFileStatuses.Downloaded;
            using (allowances.Allow(new FieldKey(nameof(AchFile), nameof(AchFile.Status))))
                await EntityEditing.SaveAsync(db, ct);
        }
        return (file.FileName, System.Text.Encoding.ASCII.GetBytes(text));
    }

    /// <summary>Loads a bank file by hand (the pickup job does it for files in the inbound folder). Needs Ach File › Add new records.</summary>
    public async Task<AchLoadResult> LoadAsync(string fileName, byte[] content, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        if (!set.CanCreate(nameof(AchFile))) throw new FieldPermissionException(["load a bank file (Ach File › Add new records)"]);
        if (content.Length > MaxFileBytes) throw new ValidationException("That file is more than 20 MB. A return file is usually well under 1 MB.");
        return await returns.LoadAsync(fileName, content, ct);
    }

    public const long MaxFileBytes = 20 * 1024 * 1024;
}
