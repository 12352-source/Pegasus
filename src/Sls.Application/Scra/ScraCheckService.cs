using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Scra;

public sealed record ScraCheckSummary(
    int ScraCheckId, DateOnly StatusDate, int PersonCount, int FileCount, string Status, DateTime CreatedAtUtc,
    int Returned, int Military, int Errors);

/// <param name="Problems">Borrowers who couldn't be sent, and why. No SSNs.</param>
public sealed record ScraMakeResult(int ScraCheckId, int PersonCount, int FileCount, IReadOnlyList<string> Problems);

public sealed record ScraFile(string FileName, byte[] Content);

/// <param name="Problems">Lines that couldn't be saved, and why. No SSNs.</param>
public sealed record ScraLoadResult(int RecordsRead, int Saved, int AlreadyLoaded, int Military, int Errors, IReadOnlyList<string> Problems);

public sealed record ScraResultLine(
    int PersonId, string AccountNumber, string Name, string? SsnLast4, short FileNumber, DateOnly? FirstLoanOpened, ScraCheckPerson Result)
{
    /// <summary>Q-92: the benefit covers service that began after the loan opened.</summary>
    public bool? ServiceBeganAfterLoanOpened =>
        Result.ActiveDutyStartDate is { } start && FirstLoanOpened is { } opened ? start > opened : null;
}

public sealed record ScraCheckReport(ScraCheckSummary Check, IReadOnlyList<ScraResultLine> People)
{
    public int NotReturned => People.Count(p => p.Result.Outcome is null);
    public int Count(string outcome) => People.Count(p => p.Result.Outcome == outcome);
}

/// <summary>A person's latest DoD answer, for the People page.</summary>
public sealed record ScraPersonResult(int ScraCheckId, DateOnly StatusDate, ScraCheckPerson Result);

/// <summary>
/// SCRA checks with the Department of Defense (Q-105, docs/02-data-model.md "SCRA check"), as HELMS's SCRACERT and SCRARETURN:
/// make a request file of borrowers, download it for DMDC, load DMDC's return, and see the results. Neither file is saved:
/// both hold full SSNs. A match is saved on the person but doesn't start the SCRA benefit (Q-92).
/// </summary>
public class ScraCheckService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector, ISsnHasher hasher,
    SaveAllowances allowances, SystemSettingService settings, BusinessClock business, ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>What the system writes on a check and its people; staff can't type any of it.</summary>
    private static readonly FieldKey[] Written =
    [
        .. new[]
        {
            nameof(ScraCheck.StatusDate), nameof(ScraCheck.PersonCount), nameof(ScraCheck.FileCount), nameof(ScraCheck.Status),
            nameof(ScraCheck.LastReturnLoadedAtUtc),
        }.Select(f => new FieldKey(nameof(ScraCheck), f)),
        .. new[]
        {
            FieldCatalog.CreateField, nameof(ScraCheckPerson.ScraCheckId), nameof(ScraCheckPerson.PersonId), nameof(ScraCheckPerson.FileNumber),
            nameof(ScraCheckPerson.CustomerRecordId), nameof(ScraCheckPerson.Outcome), nameof(ScraCheckPerson.ReturnedAtUtc),
            nameof(ScraCheckPerson.ActiveDuty), nameof(ScraCheckPerson.LeftActiveDuty), nameof(ScraCheckPerson.FutureCallUp),
            nameof(ScraCheckPerson.ActiveDutyStartDate), nameof(ScraCheckPerson.ActiveDutyEndDate), nameof(ScraCheckPerson.CallUpStartDate),
            nameof(ScraCheckPerson.CallUpEndDate), nameof(ScraCheckPerson.ServiceComponent), nameof(ScraCheckPerson.CallUpServiceComponent),
            nameof(ScraCheckPerson.MatchCode), nameof(ScraCheckPerson.ErrorCode), nameof(ScraCheckPerson.MatchedOn), nameof(ScraCheckPerson.CertificateId),
        }.Select(f => new FieldKey(nameof(ScraCheckPerson), f)),
    ];

    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanViewPage(FieldCatalog.ScraChecksPage);

    /// <summary>Making and downloading a request file: it holds full SSNs, so viewing SSNs is needed too.</summary>
    public async Task<bool> CanMakeAsync(CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        return set.CanCreate(nameof(ScraCheck)) && set.CanView(nameof(Person), nameof(Person.Ssn));
    }

    public async Task<bool> CanLoadReturnAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanUpdate(nameof(ScraCheck), nameof(ScraCheck.Status));

    public async Task<List<ScraCheckSummary>> ListAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ScraChecks.AsNoTracking().OrderByDescending(c => c.ScraCheckId).Take(200)
            .Select(c => new ScraCheckSummary(c.ScraCheckId, c.StatusDate, c.PersonCount, c.FileCount, c.Status, c.CreatedAtUtc,
                c.People.Count(p => p.Outcome != null), c.People.Count(p => p.Outcome == ScraOutcomes.Military),
                c.People.Count(p => p.Outcome == ScraOutcomes.Error)))
            .ToListAsync(ct);
    }

    /// <summary>
    /// A new check: every borrower on an active loan, or on one paid off within ScraPaidOffDays, asked about today (Q-105).
    /// Borrowers without an SSN can't be sent and are listed.
    /// </summary>
    public async Task<ScraMakeResult> MakeAsync(CancellationToken ct = default)
    {
        if (!await CanMakeAsync(ct)) throw new FieldPermissionException(["make SCRA request files (needs SCRA Check › Add new records and Person › SSN)"]);
        var today = business.Today;
        var paidOffSince = today.AddDays(-await settings.IntAsync(SystemSettingService.ScraPaidOffDays, ct));
        var perFile = await settings.IntAsync(SystemSettingService.ScraMaxRecordsPerFile, ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var borrowers = await db.People.AsNoTracking()
            .Where(p => p.LoanParties.Any(lp => lp.Role == PartyRoles.Borrower
                && (lp.Loan.LoanStatus == LoanStatuses.Active || (lp.Loan.LoanStatus == LoanStatuses.PaidOff && lp.Loan.LoanStatusDate >= paidOffSince))))
            .OrderBy(p => p.AccountNumber)
            .Select(p => new { p.PersonId, p.AccountNumber, HasSsn = p.Ssn != null })
            .ToListAsync(ct);
        var problems = borrowers.Where(b => !b.HasSsn).Select(b => $"Account {b.AccountNumber}: no SSN on file, so not sent.").ToList();
        var sent = borrowers.Where(b => b.HasSsn).ToList();
        if (sent.Count == 0) throw new ValidationException("There are no borrowers to send: none has an active or recently paid-off loan and an SSN.");

        var check = new ScraCheck { StatusDate = today, PersonCount = sent.Count, FileCount = (sent.Count + perFile - 1) / perFile };
        using (allowances.Allow(Written))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.ScraChecks.Add(check);
            await EntityEditing.SaveAsync(db, ct); // the check number goes into each customer record ID
            db.ScraCheckPeople.AddRange(sent.Select((b, i) => new ScraCheckPerson
            {
                ScraCheckId = check.ScraCheckId, PersonId = b.PersonId, FileNumber = (short)(i / perFile + 1),
                CustomerRecordId = ScraFiles.CustomerRecordId(check.ScraCheckId, b.AccountNumber),
            }));
            await EntityEditing.SaveAsync(db, ct);
            await tx.CommitAsync(ct);
        }
        return new ScraMakeResult(check.ScraCheckId, check.PersonCount, check.FileCount, problems);
    }

    /// <summary>
    /// One request file, built now from the encrypted SSNs (it's never saved). Only until the return is loaded. Each person in
    /// it gets a "viewed SSN" row in the audit log.
    /// </summary>
    public async Task<ScraFile> RequestFileAsync(int checkId, int fileNumber, CancellationToken ct = default)
    {
        if (!await CanMakeAsync(ct)) throw new FieldPermissionException(["download SCRA request files (needs SCRA Check › Add new records and Person › SSN)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var check = await db.ScraChecks.AsNoTracking().SingleOrDefaultAsync(c => c.ScraCheckId == checkId, ct)
            ?? throw new ValidationException("That SCRA check isn't on file.");
        if (check.Status != ScraCheckStatuses.Made)
            throw new ValidationException("Its return has been loaded, so the request file can't be downloaded again. Make a new check instead.");
        if (fileNumber < 1 || fileNumber > check.FileCount) throw new ValidationException($"Check {checkId} has {check.FileCount} file(s).");

        var people = await db.ScraCheckPeople.AsNoTracking()
            .Where(p => p.ScraCheckId == checkId && p.FileNumber == fileNumber).OrderBy(p => p.ScraCheckPersonId)
            .Select(p => new { p.PersonId, p.CustomerRecordId, p.Person.Ssn, p.Person.DateOfBirth, p.Person.LastName, p.Person.FirstName, p.Person.MiddleInitial })
            .ToListAsync(ct);
        var sb = new StringBuilder();
        foreach (var p in people)
        {
            if (p.Ssn is not { Length: > 0 }) continue; // removed since the check was made
            sb.Append(ScraFiles.RequestLine(new ScraRequestRecord(protector.Unprotect(p.Ssn), p.DateOfBirth, p.LastName, p.FirstName,
                p.CustomerRecordId, check.StatusDate, p.MiddleInitial))).Append("\r\n");
        }
        sb.Append(ScraFiles.EndOfFile).Append("\r\n");

        var now = clock.GetUtcNow().UtcDateTime;
        var table = db.Model.FindEntityType(typeof(Person))!.GetTableName()!;
        db.AuditLogs.AddRange(people.Select(p => new AuditLog
        {
            OccurredAtUtc = now, UserId = currentUser.UserId, Action = AuditActions.Reveal, TableName = table,
            RecordKey = p.PersonId.ToString(CultureInfo.InvariantCulture), FieldName = nameof(Person.Ssn),
        }));
        await db.SaveChangesAsync(ct);
        return new ScraFile($"SCRA_REQ_{checkId:D6}_{fileNumber}_of_{check.FileCount}.txt", Encoding.ASCII.GetBytes(sb.ToString()));
    }

    /// <summary>
    /// Loads one DMDC return file into its check (as HELMS's SLBSRRET). A record is matched by its customer record ID and must
    /// carry that person's SSN. Someone already returned in this check is left as is. The file isn't saved.
    /// </summary>
    public async Task<ScraLoadResult> LoadReturnAsync(int checkId, Stream file, CancellationToken ct = default)
    {
        if (!await CanLoadReturnAsync(ct)) throw new FieldPermissionException(["load SCRA return files (needs SCRA Check › Status = U)"]);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var check = await db.ScraChecks.SingleOrDefaultAsync(c => c.ScraCheckId == checkId, ct)
            ?? throw new ValidationException("That SCRA check isn't on file.");
        var people = await db.ScraCheckPeople.Include(p => p.Person).Where(p => p.ScraCheckId == checkId)
            .ToDictionaryAsync(p => p.CustomerRecordId, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        int read = 0, saved = 0, already = 0;
        var problems = new List<string>();
        using var reader = new StreamReader(file, Encoding.ASCII);
        var lineNumber = 0;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            lineNumber++;
            ScraReturnRecord? record;
            try { record = ScraFiles.ReadReturnLine(line); }
            catch (FormatException ex) { problems.Add($"Line {lineNumber}: {ex.Message}"); continue; }
            if (record is null) continue;
            read++;

            if (!people.TryGetValue(record.CustomerRecordId, out var person))
            {
                problems.Add($"Line {lineNumber}: customer record ID \"{record.CustomerRecordId}\" isn't in check {checkId} (borrower not found).");
                continue;
            }
            if (person.Person.SsnHmac is not { } hmac || record.Ssn.Length != 9 || !hasher.Hash(record.Ssn).AsSpan().SequenceEqual(hmac))
            {
                problems.Add($"Line {lineNumber}: account {person.Person.AccountNumber}: the SSN doesn't match the borrower's. Not saved.");
                continue;
            }
            if (person.Outcome is not null) { already++; continue; }

            person.Outcome = record.Outcome;
            person.ReturnedAtUtc = now;
            person.ActiveDuty = Flag(record.ActiveDuty);
            person.LeftActiveDuty = Flag(record.LeftActiveDuty);
            person.FutureCallUp = Flag(record.FutureCallUp);
            person.ActiveDutyStartDate = record.ActiveDutyStartDate;
            person.ActiveDutyEndDate = record.ActiveDutyEndDate;
            person.CallUpStartDate = record.CallUpStartDate;
            person.CallUpEndDate = record.CallUpEndDate;
            person.ServiceComponent = Text(record.ServiceComponent);
            person.CallUpServiceComponent = Text(record.CallUpServiceComponent);
            person.MatchCode = Flag(record.MatchCode);
            person.ErrorCode = Flag(record.ErrorCode);
            person.MatchedOn = record.MatchedOn;
            person.CertificateId = Text(record.CertificateId);
            saved++;
        }
        if (read == 0) throw new ValidationException("The file has no return records. Is it the DMDC return file?");

        check.Status = ScraCheckStatuses.Returned;
        check.LastReturnLoadedAtUtc = now;
        using (allowances.Allow(Written))
            await EntityEditing.SaveAsync(db, ct);
        var loaded = people.Values.Where(p => p.ReturnedAtUtc == now).ToList();
        return new ScraLoadResult(read, saved, already, loaded.Count(p => p.Outcome == ScraOutcomes.Military),
            loaded.Count(p => p.Outcome == ScraOutcomes.Error), problems);

        static string? Flag(string value) => value.Length == 0 ? null : value[..1];
        static string? Text(string value) => value.Length == 0 ? null : value;
    }

    public async Task<ScraCheckReport?> ReportAsync(int checkId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        var summary = (await ListAsync(ct)).FirstOrDefault(c => c.ScraCheckId == checkId);
        if (summary is null) return null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.ScraCheckPeople.AsNoTracking().Where(p => p.ScraCheckId == checkId)
            .Select(p => new
            {
                Result = p, p.Person.AccountNumber, p.Person.FirstName, p.Person.LastName, p.Person.SsnLast4,
                FirstLoanOpened = p.Person.LoanParties.Where(lp => lp.Role == PartyRoles.Borrower).Min(lp => (DateOnly?)lp.Loan.LoanOpenDate),
            })
            .OrderBy(p => p.AccountNumber)
            .ToListAsync(ct);
        return new ScraCheckReport(summary, rows.Select(r => new ScraResultLine(r.Result.PersonId, r.AccountNumber, r.FirstName + " " + r.LastName,
            r.SsnLast4, r.Result.FileNumber, r.FirstLoanOpened, r.Result)).ToList());
    }

    /// <summary>The person's latest returned answer, or nothing. Needs view access to the SCRA check results.</summary>
    public async Task<ScraPersonResult?> LatestForPersonAsync(int personId, CancellationToken ct = default)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).CanView(nameof(ScraCheckPerson), nameof(ScraCheckPerson.Outcome))) return null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ScraCheckPeople.AsNoTracking().Where(p => p.PersonId == personId && p.Outcome != null)
            .OrderByDescending(p => p.ReturnedAtUtc).ThenByDescending(p => p.ScraCheckId)
            .Select(p => new ScraPersonResult(p.ScraCheckId, p.ScraCheck.StatusDate, p))
            .FirstOrDefaultAsync(ct);
    }

    public static string OutcomeName(string? outcome) => outcome switch
    {
        ScraOutcomes.Military => "Military",
        ScraOutcomes.None => "No record of service",
        ScraOutcomes.Unknown => "Unknown",
        ScraOutcomes.Error => "Error",
        _ => "Not returned yet",
    };

    /// <summary>One row per person, SSN masked to the last 4 (CLAUDE.md: never show it in full).</summary>
    public static byte[] Csv(ScraCheckReport report) => ReportCsv.Build(
        ["Check", "Status date", "Account", "Name", "SSN", "File", "Outcome", "Active duty", "Left within 367 days", "Future call-up",
         "Active duty start", "Active duty end", "Call-up start", "Call-up end", "Service component", "Call-up component",
         "Match code", "Error code", "Matched on", "Certificate ID", "First loan opened", "Service began after loan opened"],
        report.People.Select(p => new[]
        {
            report.Check.ScraCheckId.ToString(CultureInfo.InvariantCulture), ReportCsv.Day(report.Check.StatusDate), p.AccountNumber, p.Name,
            p.SsnLast4 is { } last4 ? "***-**-" + last4 : "", p.FileNumber.ToString(CultureInfo.InvariantCulture), OutcomeName(p.Result.Outcome),
            p.Result.ActiveDuty ?? "", p.Result.LeftActiveDuty ?? "", p.Result.FutureCallUp ?? "",
            Day(p.Result.ActiveDutyStartDate), Day(p.Result.ActiveDutyEndDate), Day(p.Result.CallUpStartDate), Day(p.Result.CallUpEndDate),
            p.Result.ServiceComponent ?? "", p.Result.CallUpServiceComponent ?? "", p.Result.MatchCode ?? "", p.Result.ErrorCode ?? "",
            Day(p.Result.MatchedOn), p.Result.CertificateId ?? "", Day(p.FirstLoanOpened),
            p.ServiceBeganAfterLoanOpened switch { true => "Yes", false => "No", null => "" },
        }));

    private static string Day(DateOnly? d) => d is { } day ? ReportCsv.Day(day) : "";

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view SCRA checks"]);
    }
}
