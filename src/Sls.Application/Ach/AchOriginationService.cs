using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sls.Application.Editing;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Ach;

/// <summary>Where a built ACH file is put for the transmissions team's software to pick up (docs/02-data-model.md, "Folders and the two jobs", Q-162 b).</summary>
public interface IAchFileStore
{
    /// <summary>Writes the file under a temporary name and renames it when it is complete, so a watcher never sees half a file.</summary>
    Task WriteAsync(string folder, string subfolder, string fileName, byte[] content, CancellationToken ct);
}

/// <summary>A folder on a disk or network share.</summary>
public sealed class FolderAchFileStore : IAchFileStore
{
    public async Task WriteAsync(string folder, string subfolder, string fileName, byte[] content, CancellationToken ct)
    {
        var directory = Path.Combine(Path.GetFullPath(folder), subfolder);
        var path = PrintFiles.PathIn(directory, fileName); // refuses a name that would land outside the folder
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        await File.WriteAllBytesAsync(temporary, content, ct);
        File.Move(temporary, path, overwrite: false);
    }
}

/// <param name="Entries">Every entry in the file, the $0 prenotes included.</param>
public sealed record AchBuiltFile(string LenderCode, string FileName, DateOnly EffectiveEntryDate, int Entries, decimal TotalDebit, int AchFileId, string? Problem, int Prenotes = 0);
public sealed record AchSkipped(string LenderCode, string What, string Why);
public sealed record AchPosted(string LoanOrGroup, decimal Amount, DateOnly EffectiveDate, bool Posted, string? Problem);

public sealed record AchBuildSummary(DateOnly RunDate, DateOnly EffectiveEntryDate, bool DryRun, IReadOnlyList<AchBuiltFile> Files, IReadOnlyList<AchSkipped> Skipped,
    IReadOnlyList<AchPosted> Posted)
{
    public bool HasProblems => Skipped.Count > 0 || Files.Any(f => f.Problem is not null) || Posted.Any(p => !p.Posted);
}

/// <summary>
/// The nightly ACH job's two jobs (docs/02-data-model.md, "ACH files: origination, returns and notifications of change", R-109 – R-111):
/// post the debits that have reached their effective date, then build each lender's file for the next banking day. Runs as SYSTEM.
/// A debit is one entry per ACH bill (a billing group's bill is one entry, R-41), for the bill's total due cut to what can still be paid.
/// Safe to run again: a bill with an entry is never built twice, and a posted entry is never posted twice.
/// </summary>
public class AchOriginationService(IDbContextFactory<SlsDbContext> dbFactory, ISensitiveDataProtector protector, BusinessClock business, IConfiguration configuration,
    IAchFileStore store, PaymentService payments, BillingGroupService groups)
{
    /// <summary>
    /// A bill whose debit date is older than this many days before the file's effective date is not debited late by surprise: it is listed, not built.
    /// </summary>
    public const int CatchUpDays = 5;

    public const string OutboundFolderSetting = "Ach:OutboundFolder";
    public const string FileNamePatternSetting = "Ach:FileNamePattern";
    public const string DefaultFileNamePattern = "{lender}_ACH_{date}_{modifier}.ach";

    public async Task<AchBuildSummary> RunAsync(DateOnly runDate, bool dryRun, CancellationToken ct = default)
    {
        var posted = dryRun ? [] : await PostDueAsync(runDate, ct);
        var effective = BankingDays.NextAfter(runDate);
        var files = new List<AchBuiltFile>();
        var skipped = new List<AchSkipped>();

        List<int> lenderIds;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            lenderIds = await db.BillingStatements.AsNoTracking()
                .Where(b => b.BillType == BillTypes.Ach && b.AchDebitDate != null && b.AchDebitDate <= effective && b.AchDebitDate >= effective.AddDays(-CatchUpDays)
                    && b.PrintStatus != BillPrintStatuses.Cancelled && b.PrintStatus != BillPrintStatuses.Replaced
                    && !db.AchEntries.Any(e => e.BillingStatementId == b.BillingStatementId))
                .Select(b => b.LenderId).Distinct().OrderBy(id => id).ToListAsync(ct);
            // A lender that sends prenotes also gets a file for an ACH account not yet tested, even with nothing to debit (R-26).
            var prenoteLenders = await db.BillingGroups.AsNoTracking()
                .Where(g => g.Lender.AchSendPrenotes && g.PaymentMethod == PaymentMethods.Ach && g.AchPrenoteDate == null && g.Loans.Any(l => l.LoanStatus == LoanStatuses.Active))
                .Select(g => g.LenderId).Distinct().ToListAsync(ct);
            // And one with a staff-requested retry of a returned debit waiting.
            var retryLenders = await db.AchEntries.AsNoTracking()
                .Where(e => e.RetryRequestedDate != null && e.Status == AchEntryStatuses.Returned && !db.AchEntries.Any(r => r.RetryOfAchEntryId == e.AchEntryId))
                .Select(e => e.AchFile.LenderId).Distinct().ToListAsync(ct);
            lenderIds = [.. lenderIds.Union(prenoteLenders).Union(retryLenders).Order()];
        }

        foreach (var lenderId in lenderIds)
        {
            try { await BuildForLenderAsync(lenderId, runDate, effective, dryRun, files, skipped, ct); }
            catch (Exception ex) when (ex is ValidationException or DbUpdateException or IOException)
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var code = await db.Lenders.AsNoTracking().Where(l => l.LenderId == lenderId).Select(l => l.LenderCode).SingleAsync(ct);
                skipped.Add(new(code, "the whole file", ex is DbUpdateException ? ex.InnerException?.Message ?? ex.Message : ex.Message));
            }
        }

        // Bills too old to debit now (up to 45 days back): listed, so a person looks at them (R-115), never debited late by surprise.
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var missed = await db.BillingStatements.AsNoTracking()
                .Where(b => b.BillType == BillTypes.Ach && b.AchDebitDate != null && b.AchDebitDate < effective.AddDays(-CatchUpDays) && b.AchDebitDate >= effective.AddDays(-45)
                    && b.PrintStatus != BillPrintStatuses.Cancelled && b.PrintStatus != BillPrintStatuses.Replaced
                    && !db.AchEntries.Any(e => e.BillingStatementId == b.BillingStatementId))
                .Select(b => new { b.Lender.LenderCode, b.BillingStatementId, b.AchDebitDate, b.DueDate }).ToListAsync(ct);
            skipped.AddRange(missed.Select(m => new AchSkipped(m.LenderCode, $"bill {m.BillingStatementId} (debit date {m.AchDebitDate:yyyy-MM-dd})",
                $"its debit date is more than {CatchUpDays} days past, so it was not debited late; take it up with the borrower")));
        }
        return new AchBuildSummary(runDate, effective, dryRun, files, skipped, posted);
    }

    // ---- posting ----

    /// <summary>Posts every built debit whose effective date has come as a payment (or a group payment), source ACH (Q-75, proposed).</summary>
    public async Task<List<AchPosted>> PostDueAsync(DateOnly today, CancellationToken ct = default)
    {
        var result = new List<AchPosted>();
        List<int> ids;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            ids = await db.AchEntries.AsNoTracking()
                .Where(e => e.Status == AchEntryStatuses.Built && !e.IsPrenote && e.PaymentId == null && e.GroupPaymentId == null && e.AchFile.EffectiveEntryDate <= today)
                .OrderBy(e => e.AchEntryId).Select(e => e.AchEntryId).ToListAsync(ct);

        foreach (var id in ids)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var entry = await db.AchEntries.Include(e => e.AchFile).SingleAsync(e => e.AchEntryId == id, ct);
            var effective = entry.AchFile.EffectiveEntryDate!.Value;
            string label;
            try
            {
                if (entry.BillingGroupId is { } groupId)
                {
                    label = $"group {groupId}";
                    entry.GroupPaymentId = await groups.PostPaymentAsync(groupId, entry.Amount, effective, PaymentSources.Ach, null, ct: ct);
                }
                else
                {
                    var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == entry.LoanId, ct);
                    label = $"loan {loan.LoanNumber}";
                    entry.PaymentId = await payments.PostAsync(loan.LoanId, loan.RowVersion, entry.Amount, effective, PaymentSources.Ach, null, ct: ct);
                }
                entry.Status = AchEntryStatuses.Posted;
                await db.SaveChangesAsync(ct);
                result.Add(new(label, entry.Amount, effective, true, null));
            }
            catch (ValidationException ex)
            {
                // e.g. a payment came in meanwhile and the debit is now more than is owed: staff look at it (R-115).
                entry.Status = AchEntryStatuses.Problem;
                entry.Problem = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message;
                await db.SaveChangesAsync(ct);
                result.Add(new(entry.BillingGroupId is { } g ? $"group {g}" : $"loan id {entry.LoanId}", entry.Amount, effective, false, ex.Message));
            }
        }
        return result;
    }

    // ---- building ----

    /// <summary>One entry to write: a bill's debit, or (<paramref name="Prenote"/>, no bill, $0) a group's account test.</summary>
    private sealed record Candidate(BillingStatement? Bill, int? GroupId, int? LoanId, string Routing, string Account, string AccountType, string EntryClass, int? AuthorizationId,
        string Identification, string Name, decimal Amount, BillingGroup? Prenote = null, AchEntry? RetryOf = null);

    private async Task BuildForLenderAsync(int lenderId, DateOnly runDate, DateOnly effective, bool dryRun, List<AchBuiltFile> files, List<AchSkipped> skipped, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var lender = await db.Lenders.SingleAsync(l => l.LenderId == lenderId, ct);
        var missing = NachaRules.MissingLenderFields(lender);
        if (missing.Count > 0)
        {
            skipped.Add(new(lender.LenderCode, "the lender's file", $"the lender's NACHA settings are missing: {string.Join(", ", missing)}"));
            return;
        }
        if (lender.AchBalancedFile && (lender.AchRoutingNumber is null || lender.AchAccountNumber is not { Length: > 0 }))
        {
            skipped.Add(new(lender.LenderCode, "the lender's file", "a balanced file needs the lender's own ACH routing and account numbers"));
            return;
        }

        var bills = await db.BillingStatements
            .Include(b => b.Person).Include(b => b.BillingGroup).Include(b => b.Loans).ThenInclude(l => l.Loan)
            .Where(b => b.LenderId == lenderId && b.BillType == BillTypes.Ach && b.AchDebitDate != null && b.AchDebitDate <= effective && b.AchDebitDate >= effective.AddDays(-CatchUpDays)
                && b.PrintStatus != BillPrintStatuses.Cancelled && b.PrintStatus != BillPrintStatuses.Replaced
                && !db.AchEntries.Any(e => e.BillingStatementId == b.BillingStatementId))
            .OrderBy(b => b.BillingStatementId).ToListAsync(ct);

        var candidates = new List<Candidate>();
        foreach (var bill in bills)
        {
            var reason = await CandidateAsync(db, lender, bill, effective, candidates, ct);
            if (reason is not null) skipped.Add(new(lender.LenderCode, $"bill {bill.BillingStatementId} ({(bill.BillingGroup is { } g ? $"group {g.GroupNumber} of account {bill.Person.AccountNumber}" : $"loan {bill.Loans.FirstOrDefault()?.Loan.LoanNumber}")})", reason));
        }
        if (lender.AchSendPrenotes) await AddPrenotesAsync(db, lender, candidates, skipped, ct);
        await AddRetriesAsync(db, lender, effective, dryRun, candidates, skipped, ct);
        if (candidates.Count == 0) return;

        // Trace numbers: the ODFI's 8 digits and a 7-digit sequence, one after the last used for that ODFI.
        var odfi = lender.AchOriginatingDfiId!;
        var last = await db.AchEntries.AsNoTracking().Where(e => e.TraceNumber.StartsWith(odfi)).Select(e => e.TraceNumber).OrderByDescending(t => t).FirstOrDefaultAsync(ct);
        var sequence = last is null ? 0L : long.Parse(last[8..], CultureInfo.InvariantCulture);
        string NextTrace() => odfi + (++sequence).ToString(CultureInfo.InvariantCulture).PadLeft(7, '0');

        var plan = new List<(Candidate Candidate, string Trace)>();
        var batches = new List<AchBatch>();
        var number = 0;
        // One batch per entry class, and the retries of returned debits in their own batch: Nacha wants "RETRY PYMT" as the description of reinitiated entries.
        foreach (var group in candidates.GroupBy(c => (c.EntryClass, Retry: c.RetryOf is not null)).OrderBy(g => g.Key.EntryClass, StringComparer.Ordinal).ThenBy(g => g.Key.Retry))
        {
            var lines = new List<AchEntryLine>();
            foreach (var c in group)
            {
                var trace = NextTrace();
                plan.Add((c, trace));
                lines.Add(new AchEntryLine(c.Prenote is null ? AchTransactionCodes.DebitFor(c.AccountType) : AchTransactionCodes.PrenoteFor(c.AccountType), c.Routing, c.Account, c.Amount,
                    c.Identification, c.Name, c.EntryClass == AchEntryClasses.Web ? "R" : "", trace));
            }
            string? offsetTrace = null;
            if (lender.AchBalancedFile && lines.Sum(l => l.Amount) > 0m) // a batch of prenotes only has nothing to offset
            {
                // The offsetting credit to the lender's own account, so the file balances (R-26).
                offsetTrace = NextTrace();
                lines.Add(new AchEntryLine(AchTransactionCodes.CheckingCredit, lender.AchRoutingNumber!, protector.Unprotect(lender.AchAccountNumber!), lines.Sum(l => l.Amount),
                    "OFFSET", lender.AchCompanyName!, "", offsetTrace));
            }
            batches.Add(new AchBatch(new AchBatchHeader(lender.AchServiceClassCode, lender.AchCompanyName!, lender.AchCompanyDiscretionaryData, lender.AchCompanyId!, group.Key.EntryClass,
                group.Key.Retry ? AchRetryRules.EntryDescription : lender.AchCompanyEntryDescription!, effective, odfi, ++number), lines));
        }

        var dayStart = business.ToUtc(runDate.ToDateTime(TimeOnly.MinValue));
        var created = await db.AchFiles.CountAsync(f => f.LenderId == lenderId && f.Direction == AchFileDirections.Origination && f.CreatedAtUtc >= dayStart && f.CreatedAtUtc < dayStart.AddDays(1), ct);
        var modifier = ModifierFor(created);
        var header = new AchFileHeader(lender.AchImmediateDestination!, lender.AchImmediateDestinationName!, lender.AchImmediateOrigin!, lender.AchImmediateOriginName!, business.Now, modifier);
        var text = NachaFile.Build(header, batches);
        if (NachaFile.Check(text) is { Count: > 0 } problems)
        {
            skipped.Add(new(lender.LenderCode, "the lender's file", "the file failed its checks and was not written: " + string.Join("; ", problems.Take(5))));
            return;
        }

        var (entryCount, totalDebit) = NachaFile.Totals(batches);
        var name = FileName(lender.LenderCode, runDate, modifier);
        if (dryRun)
        {
            files.Add(new(lender.LenderCode, name, effective, entryCount, totalDebit, 0, null, candidates.Count(c => c.Prenote is not null)));
            return;
        }

        var bytes = Encoding.ASCII.GetBytes(text);
        var file = new AchFile
        {
            LenderId = lenderId, Direction = AchFileDirections.Origination, FileName = name, FileIdModifier = modifier, EffectiveEntryDate = effective, EntryCount = entryCount, TotalDebit = totalDebit,
            ContentHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Content = protector.Protect(text), Status = AchFileStatuses.Built,
        };
        foreach (var (c, trace) in plan)
        {
            db.AchEntries.Add(new AchEntry
            {
                AchFile = file, LoanId = c.LoanId, BillingGroupId = c.GroupId, BillingStatementId = c.Bill?.BillingStatementId, TraceNumber = trace, EntryClass = c.EntryClass,
                TransactionCode = c.Prenote is null ? AchTransactionCodes.DebitFor(c.AccountType) : AchTransactionCodes.PrenoteFor(c.AccountType), Amount = c.Amount,
                IsPrenote = c.Prenote is not null, RetryOfAchEntryId = c.RetryOf?.AchEntryId, LoanAchAuthorizationId = c.AuthorizationId, Status = AchEntryStatuses.Built,
            });
            if (c.Prenote is { } tested) tested.AchPrenoteDate = effective; // saved with the entry: the group isn't prenoted twice, and its debits wait for it
        }
        // Saved before the file is written: the trace numbers are never made again (R-110).
        await db.SaveChangesAsync(ct);

        string? writeProblem = null;
        if (configuration[OutboundFolderSetting] is { Length: > 0 } folder)
        {
            try { await store.WriteAsync(folder, lender.LenderCode, name, bytes, ct); }
            catch (IOException ex) { writeProblem = $"the file is saved but could not be written to the outbound folder: {ex.Message}"; }
        }
        else writeProblem = $"the file is saved, but {OutboundFolderSetting} isn't set, so nothing was written to a folder";
        if (writeProblem is not null)
        {
            file.Problem = writeProblem.Length > 500 ? writeProblem[..500] : writeProblem;
            await db.SaveChangesAsync(ct);
        }
        files.Add(new(lender.LenderCode, name, effective, entryCount, totalDebit, file.AchFileId, writeProblem, candidates.Count(c => c.Prenote is not null)));
    }

    /// <summary>The payoff of these loans on a day, added up (each worked out on its own, in a scratch context: nothing is saved). Null if one isn't on file.</summary>
    public async Task<decimal?> OwedAsync(IEnumerable<int> loanIds, DateOnly on, CancellationToken ct = default)
    {
        var owed = 0m;
        foreach (var loanId in loanIds)
        {
            await using var scratch = await dbFactory.CreateDbContextAsync(ct);
            var ledger = await LoanLedger.LoadAsync(scratch, loanId, on, ct);
            if (ledger is null) return null;
            owed += ledger.PayoffOn(on);
        }
        return owed;
    }

    /// <summary>
    /// Adds the retries staff asked for (<see cref="AchEntry.RetryRequestedDate"/> on a returned debit) as new entries for the same amount, in their own batch.
    /// A request that can't go out is cleared with the reason in <see cref="AchEntry.RetryProblem"/> (and listed in the job's skipped list), so staff can decide again.
    /// </summary>
    private async Task AddRetriesAsync(SlsDbContext db, Lender lender, DateOnly effective, bool dryRun, List<Candidate> into, List<AchSkipped> skipped, CancellationToken ct)
    {
        var requests = await db.AchEntries.Include(e => e.AchFile)
            .Where(e => e.AchFile.LenderId == lender.LenderId && e.RetryRequestedDate != null && e.Status == AchEntryStatuses.Returned && !e.IsPrenote
                && !db.AchEntries.Any(r => r.RetryOfAchEntryId == e.AchEntryId))
            .OrderBy(e => e.AchEntryId).ToListAsync(ct);
        var changed = false;
        foreach (var original in requests)
        {
            // The debit was for a billing group, or (a loan with no group, decided 2026-11-24) for the loan itself.
            var group = original.BillingGroupId is { } groupId
                ? await db.BillingGroups.Include(g => g.Person).Include(g => g.Loans).SingleOrDefaultAsync(g => g.BillingGroupId == groupId, ct) : null;
            var loan = group is null && original.BillingGroupId is null && original.LoanId is { } loanId
                ? await db.Loans.Include(l => l.Parties).ThenInclude(p => p.Person).SingleOrDefaultAsync(l => l.LoanId == loanId, ct) : null;
            string? method = null, routing = null, accountType = null;
            byte[]? encrypted = null;
            if (group is not null) (method, routing, encrypted, accountType) = (group.PaymentMethod, group.AchRoutingNumber, group.AchAccountNumber, group.AchAccountType);
            else if (loan is not null) (method, routing, encrypted, accountType) = (loan.PaymentMethod, loan.AchRoutingNumber, loan.AchAccountNumber, loan.AchAccountType);
            var account = encrypted is { Length: > 0 } data ? protector.Unprotect(data) : null;
            var loansOwed = group is not null ? group.Loans.ToList() : loan is not null ? [loan] : [];
            var label = $"retry of trace {original.TraceNumber}";
            string? reason = null;
            if (group is null && loan is null) reason = "the loan or billing group of the debit isn't on file";
            else if (method != PaymentMethods.Ach) reason = "the borrower is no longer on ACH";
            else if (!BankNumbers.IsValidRoutingNumber(routing) || !BankNumbers.IsValidAccountNumber(account)) reason = "the routing or account number isn't valid";
            else if (loansOwed.Any(l => l.LoanStatus != LoanStatuses.Active)) reason = group is not null ? "a loan in the group isn't active" : "the loan isn't active";
            else if (group is not null && lender.AchSendPrenotes && group.AchPrenoteDate is null) reason = "the bank details changed and haven't been tested with a prenote yet";
            else if (effective > original.AchFile.EffectiveEntryDate!.Value.AddDays(AchRetryRules.MaxDaysAfterOriginal)) reason = $"it is more than {AchRetryRules.MaxDaysAfterOriginal} days after the original debit";
            else if (await OwedAsync(loansOwed.Select(l => l.LoanId), effective, ct) is not { } owed || owed < original.Amount)
                reason = "the borrower now owes less than the returned debit, and a retry must be for the same amount";

            if (reason is not null)
            {
                skipped.Add(new(lender.LenderCode, label, reason));
                if (!dryRun)
                {
                    (original.RetryProblem, original.RetryRequestedDate, original.RetryRequestedByUserId) = ($"Not sent: {reason}.", null, null);
                    if (original.RetryProblem.Length > 300) original.RetryProblem = original.RetryProblem[..300];
                    changed = true;
                }
                continue;
            }
            var person = group?.Person ?? loan!.Parties.Where(p => p.Role == PartyRoles.Borrower).OrderBy(p => p.Sequence).Select(p => p.Person).FirstOrDefault();
            into.Add(new Candidate(null, group?.BillingGroupId, group is null ? loan!.LoanId : null, routing!, account!, accountType!, original.EntryClass, original.LoanAchAuthorizationId,
                group is not null ? $"{group.Person.AccountNumber}G{group.GroupNumber}" : loan!.LoanNumber, person is null ? "BORROWER" : $"{person.FirstName} {person.LastName}", original.Amount, RetryOf: original));
        }
        if (changed) await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Adds a $0 prenote for every ACH billing group of a lender that sends prenotes whose current bank details haven't been tested (Q-167 answers 2026-11-23:
    /// sent in the next file after sign-up or a change). The group's AchPrenoteDate is set when the entry is saved; its debits wait for it (see <see cref="CandidateAsync"/>).
    /// </summary>
    private async Task AddPrenotesAsync(SlsDbContext db, Lender lender, List<Candidate> into, List<AchSkipped> skipped, CancellationToken ct)
    {
        var groups = await db.BillingGroups.Include(g => g.Person).Include(g => g.Loans)
            .Where(g => g.LenderId == lender.LenderId && g.PaymentMethod == PaymentMethods.Ach && g.AchPrenoteDate == null && g.Loans.Any(l => l.LoanStatus == LoanStatuses.Active))
            .OrderBy(g => g.BillingGroupId).ToListAsync(ct);
        foreach (var group in groups)
        {
            var label = $"prenote for group {group.GroupNumber} of account {group.Person.AccountNumber}";
            var account = group.AchAccountNumber is { Length: > 0 } data ? protector.Unprotect(data) : null;
            if (!BankNumbers.IsValidRoutingNumber(group.AchRoutingNumber) || !BankNumbers.IsValidAccountNumber(account))
            {
                skipped.Add(new(lender.LenderCode, label, "the routing or account number isn't valid"));
                continue;
            }
            var loanIds = group.Loans.Select(l => l.LoanId).ToList();
            var authorization = await db.LoanAchAuthorizations.AsNoTracking().Where(a => loanIds.Contains(a.LoanId)).OrderByDescending(a => a.LoanAchAuthorizationId)
                .Select(a => new { a.LoanAchAuthorizationId, a.Action, a.EntryClass }).FirstOrDefaultAsync(ct);
            var web = authorization is { Action: not AchAuthorizationActions.Stop, EntryClass: AchEntryClasses.Web };
            into.Add(new Candidate(null, group.BillingGroupId, null, group.AchRoutingNumber!, account!, group.AchAccountType, web ? AchEntryClasses.Web : AchEntryClasses.Ppd,
                web ? authorization!.LoanAchAuthorizationId : null, $"{group.Person.AccountNumber}G{group.GroupNumber}", $"{group.Person.FirstName} {group.Person.LastName}", 0m, group));
        }
    }

    /// <summary>A, B, C, … then 0 – 9: unique for a lender's files made on the same day.</summary>
    public static string ModifierFor(int filesAlreadyMadeToday) =>
        filesAlreadyMadeToday < 26 ? ((char)('A' + filesAlreadyMadeToday)).ToString()
        : filesAlreadyMadeToday < 36 ? ((char)('0' + filesAlreadyMadeToday - 26)).ToString()
        : throw new ValidationException("More than 36 ACH files were made for this lender today.");

    private string FileName(string lenderCode, DateOnly date, string modifier) =>
        (configuration[FileNamePatternSetting] is { Length: > 0 } pattern ? pattern : DefaultFileNamePattern)
            .Replace("{lender}", lenderCode, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{modifier}", modifier, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks one bill and, if it can be debited, adds a candidate. Returns why not, or null.</summary>
    private async Task<string?> CandidateAsync(SlsDbContext db, Lender lender, BillingStatement bill, DateOnly effective, List<Candidate> into, CancellationToken ct)
    {
        var group = bill.BillingGroup;
        var loans = bill.Loans.Select(l => l.Loan).ToList();
        if (loans.Count == 0) return "the bill has no loans";

        string? method, routing, accountType;
        byte[]? encrypted;
        if (group is not null)
            (method, routing, encrypted, accountType) = (group.PaymentMethod, group.AchRoutingNumber, group.AchAccountNumber, group.AchAccountType);
        else
            (method, routing, encrypted, accountType) = (loans[0].PaymentMethod, loans[0].AchRoutingNumber, loans[0].AchAccountNumber, loans[0].AchAccountType);
        if (method != PaymentMethods.Ach) return "it is no longer on ACH";
        if (!BankNumbers.IsValidRoutingNumber(routing)) return "the routing number isn't valid";
        var account = encrypted is { Length: > 0 } data ? protector.Unprotect(data) : null;
        if (!BankNumbers.IsValidAccountNumber(account)) return "the account number isn't valid";
        if (loans.Any(l => l.LoanStatus != LoanStatuses.Active)) return "a loan on the bill isn't active";

        // A lender that sends prenotes: the account is tested first, and the first debit waits the lender's number of banking days after the prenote.
        // A bill whose own debit date comes before that is not debited at all (Q-167, answered 2026-11-23); the next bill is.
        if (lender.AchSendPrenotes && group is not null)
        {
            if (group.AchPrenoteDate is not { } tested) return "its bank account hasn't been tested with a prenote yet (one goes in the next file); this bill is not debited";
            var ends = BankingDays.Add(tested, lender.AchPrenoteWaitDays);
            if (bill.AchDebitDate is { } debitDate && ends > debitDate) return $"the account's prenote wait ends {ends:yyyy-MM-dd}, after this bill's debit date; this bill is not debited";
        }

        // Pay no more than is owed on the debit date: each loan's payoff is worked out on its own, then summed (a scratch context: nothing is saved).
        if (await OwedAsync(loans.Select(l => l.LoanId), effective, ct) is not { } owed) return "a loan on the bill is no longer on file";
        var amount = Math.Min(bill.TotalDue, owed);
        if (amount <= 0m) return owed <= 0m ? "nothing is owed" : "the bill's total due is $0.00";

        // WEB when the borrower signed up through the portal (their consent is kept, Q-101); PPD otherwise.
        var loanIds = loans.Select(l => l.LoanId).ToList();
        var authorization = await db.LoanAchAuthorizations.AsNoTracking().Where(a => loanIds.Contains(a.LoanId)).OrderByDescending(a => a.LoanAchAuthorizationId)
            .Select(a => new { a.LoanAchAuthorizationId, a.Action, a.EntryClass }).FirstOrDefaultAsync(ct);
        var web = authorization is { Action: not AchAuthorizationActions.Stop, EntryClass: AchEntryClasses.Web };
        var person = bill.Person;
        into.Add(new Candidate(bill, group?.BillingGroupId, group is null ? loans[0].LoanId : null, routing!, account!, accountType,
            web ? AchEntryClasses.Web : AchEntryClasses.Ppd, web ? authorization!.LoanAchAuthorizationId : null,
            group is not null ? $"{person.AccountNumber}G{group.GroupNumber}" : loans[0].LoanNumber,
            $"{person.FirstName} {person.LastName}", amount));
        return null;
    }
}
