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
        int ReturnedCount, decimal ReturnedAmount, int OpenCount, int ProblemCount, string Check, int LenderId = 0, decimal? SettledAmount = null)
    {
        /// <summary>What the bank should settle for the day if nothing else comes back: debits sent less debits returned.</summary>
        public decimal NetExpected => DebitAmount - ReturnedAmount;
        /// <summary>What the bank settled less what Pegasus expected, once staff have typed the bank's figure in (Q-162 d); null until then.</summary>
        public decimal? Difference => SettledAmount is { } s ? s - NetExpected : null;
        public bool NeedsLook => OpenCount > 0 || ProblemCount > 0 || Difference is not null and not 0m;
    }

    public const int DailyTotalsDays = 30;

    /// <summary>
    /// The daily control totals: for each lender and effective entry date in the last <see cref="DailyTotalsDays"/> days, what was sent (debits and prenotes), what was posted
    /// as payments, what the bank returned, and anything not accounted for (a debit past its date that isn't posted, or one with a problem). Newest day first.
    /// </summary>
    public async Task<List<AchDailyTotal>> DailyTotalsAsync(int? lenderId, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var today = asOf ?? business.Today;
        var since = today.AddDays(-DailyTotalsDays);
        var query = db.AchEntries.AsNoTracking().Where(e => e.AchFile.Direction == AchFileDirections.Origination && e.AchFile.EffectiveEntryDate >= since);
        if (lenderId is { } l) query = query.Where(e => e.AchFile.LenderId == l);
        var entries = await query.Select(e => new
        {
            Effective = e.AchFile.EffectiveEntryDate!.Value, e.AchFile.LenderId, e.AchFile.Lender.LenderCode, e.AchFileId, e.IsPrenote, e.Amount, e.Status, Posted = e.PaymentId != null || e.GroupPaymentId != null,
        }).ToListAsync(ct);

        // The bank's settled figure, typed in by staff (Q-162 d): shown only to someone who may see it.
        var settled = new Dictionary<(int LenderId, DateOnly Date), decimal>();
        if (set.CanView(nameof(AchSettlement), nameof(AchSettlement.SettledAmount)))
        {
            var typed = db.AchSettlements.AsNoTracking().Where(s => s.EffectiveDate >= since);
            if (lenderId is { } onlyLender) typed = typed.Where(s => s.LenderId == onlyLender);
            foreach (var s in await typed.ToListAsync(ct)) settled[(s.LenderId, s.EffectiveDate)] = s.SettledAmount;
        }

        return [.. entries.GroupBy(e => (e.Effective, e.LenderId, e.LenderCode)).OrderByDescending(g => g.Key.Effective).ThenBy(g => g.Key.LenderCode, StringComparer.Ordinal).Select(g =>
        {
            var debits = g.Where(e => !e.IsPrenote).ToList();
            var open = g.Key.Effective <= today ? debits.Count(e => e.Status == AchEntryStatuses.Built) : 0;
            var problems = debits.Count(e => e.Status == AchEntryStatuses.Problem);
            var returned = debits.Where(e => e.Status == AchEntryStatuses.Returned).Sum(e => e.Amount);
            decimal? bank = settled.TryGetValue((g.Key.LenderId, g.Key.Effective), out var typedAmount) ? typedAmount : null;
            var difference = bank is { } b ? b - (debits.Sum(e => e.Amount) - returned) : (decimal?)null;
            var differs = difference is { } d && d != 0m ? $"the bank settled {Math.Abs(d):C} {(d > 0 ? "more" : "less")} than net expected" : null;
            var check = open > 0 || problems > 0 || differs is not null
                ? "Needs a look: " + string.Join(", ", new[] { open > 0 ? $"{open} not posted" : null, problems > 0 ? $"{problems} with a problem" : null, differs }.OfType<string>())
                : g.Key.Effective > today ? "Not due yet" : "OK";
            return new AchDailyTotal(g.Key.Effective, g.Key.LenderCode, g.Select(e => e.AchFileId).Distinct().Count(), debits.Count, debits.Sum(e => e.Amount), g.Count(e => e.IsPrenote),
                debits.Count(e => e.Posted), debits.Where(e => e.Posted).Sum(e => e.Amount), debits.Count(e => e.Status == AchEntryStatuses.Returned),
                returned, open, problems, check, g.Key.LenderId, bank);
        })];
    }

    /// <summary>The largest figure a settled amount may be (decimal(19,2) holds more, but nothing a lender settles in a day comes near it).</summary>
    public const decimal MaxSettledAmount = 999_999_999_999.99m;

    /// <summary>
    /// Records what the bank settled for a lender's debits on a day, from the bank's report (Q-162 d): a new figure, or one that replaces the figure typed before. Needs
    /// Ach Settlement › Settled Amount = U (and Add new records for the first figure of a day). The day must be one on which Pegasus built a debit file for the lender.
    /// </summary>
    public async Task SetSettledAsync(int lenderId, DateOnly effectiveDate, decimal amount, CancellationToken ct = default)
    {
        var set = await RequireViewAsync(ct);
        if (!set.CanUpdate(nameof(AchSettlement), nameof(AchSettlement.SettledAmount))) throw new FieldPermissionException(["enter the bank's settled amount (Ach Settlement › Settled Amount)"]);
        if (amount < 0m) throw new ValidationException("The settled amount can't be negative.");
        if (decimal.Round(amount, 2) != amount) throw new ValidationException("Enter the amount in dollars and cents.");
        if (amount > MaxSettledAmount) throw new ValidationException($"The settled amount can be at most {MaxSettledAmount:C}.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.AchFiles.AnyAsync(f => f.LenderId == lenderId && f.Direction == AchFileDirections.Origination && f.EffectiveEntryDate == effectiveDate, ct))
            throw new ValidationException("Pegasus built no debit file for that lender and day.");
        var row = await db.AchSettlements.SingleOrDefaultAsync(s => s.LenderId == lenderId && s.EffectiveDate == effectiveDate, ct);
        if (row is null)
        {
            if (!set.CanCreate(nameof(AchSettlement))) throw new FieldPermissionException(["enter the first settled amount for a day (Ach Settlement › Add new records)"]);
            db.AchSettlements.Add(new AchSettlement { LenderId = lenderId, EffectiveDate = effectiveDate, SettledAmount = amount });
        }
        else row.SettledAmount = amount;
        await EntityEditing.SaveAsync(db, ct);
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
