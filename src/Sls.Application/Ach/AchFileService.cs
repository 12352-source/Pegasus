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

public sealed record AchEntryRow(int AchEntryId, string For, string TraceNumber, string EntryClass, string TransactionCode, decimal Amount, string Status, string? Problem, bool Resolved, bool Retry = false);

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

    /// <summary>One lender's debits for one effective entry date, added up from the entries in the files Pegasus built (R-115, Q-167 c).</summary>
    /// <param name="Check">"OK", "Not due yet", or what needs a look.</param>
    public sealed record AchDailyTotal(DateOnly EffectiveDate, string LenderCode, int Files, int DebitCount, decimal DebitAmount, int Prenotes, int PostedCount, decimal PostedAmount,
        int ReturnedCount, decimal ReturnedAmount, int OpenCount, int ProblemCount, string Check)
    {
        /// <summary>What the bank should settle for the day if nothing else comes back: debits sent less debits returned. The bank's own figure joins this when its package is known (Q-162).</summary>
        public decimal NetExpected => DebitAmount - ReturnedAmount;
        public bool NeedsLook => OpenCount > 0 || ProblemCount > 0;
    }

    public const int DailyTotalsDays = 30;

    /// <summary>
    /// The daily control totals: for each lender and effective entry date in the last <see cref="DailyTotalsDays"/> days, what was sent (debits and prenotes), what was posted
    /// as payments, what the bank returned, and anything not accounted for (a debit past its date that isn't posted, or one with a problem). Newest day first.
    /// </summary>
    public async Task<List<AchDailyTotal>> DailyTotalsAsync(int? lenderId, DateOnly? asOf = null, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var today = asOf ?? business.Today;
        var since = today.AddDays(-DailyTotalsDays);
        var query = db.AchEntries.AsNoTracking().Where(e => e.AchFile.Direction == AchFileDirections.Origination && e.AchFile.EffectiveEntryDate >= since);
        if (lenderId is { } l) query = query.Where(e => e.AchFile.LenderId == l);
        var entries = await query.Select(e => new
        {
            Effective = e.AchFile.EffectiveEntryDate!.Value, e.AchFile.Lender.LenderCode, e.AchFileId, e.IsPrenote, e.Amount, e.Status, Posted = e.PaymentId != null || e.GroupPaymentId != null,
        }).ToListAsync(ct);

        return [.. entries.GroupBy(e => (e.Effective, e.LenderCode)).OrderByDescending(g => g.Key.Effective).ThenBy(g => g.Key.LenderCode, StringComparer.Ordinal).Select(g =>
        {
            var debits = g.Where(e => !e.IsPrenote).ToList();
            var open = g.Key.Effective <= today ? debits.Count(e => e.Status == AchEntryStatuses.Built) : 0;
            var problems = debits.Count(e => e.Status == AchEntryStatuses.Problem);
            var check = open > 0 || problems > 0
                ? "Needs a look: " + string.Join(", ", new[] { open > 0 ? $"{open} not posted" : null, problems > 0 ? $"{problems} with a problem" : null }.OfType<string>())
                : g.Key.Effective > today ? "Not due yet" : "OK";
            return new AchDailyTotal(g.Key.Effective, g.Key.LenderCode, g.Select(e => e.AchFileId).Distinct().Count(), debits.Count, debits.Sum(e => e.Amount), g.Count(e => e.IsPrenote),
                debits.Count(e => e.Posted), debits.Where(e => e.Posted).Sum(e => e.Amount), debits.Count(e => e.Status == AchEntryStatuses.Returned),
                debits.Where(e => e.Status == AchEntryStatuses.Returned).Sum(e => e.Amount), open, problems, check);
        })];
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
            [.. entries.Select(e => new AchEntryRow(e.AchEntryId, labels.GetValueOrDefault(e.AchEntryId) ?? "", e.TraceNumber, e.EntryClass, e.TransactionCode, e.Amount, e.Status, e.Problem, e.ResolvedDate is not null, e.RetryOfAchEntryId != null))],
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
