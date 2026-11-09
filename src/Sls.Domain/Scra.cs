using System.Globalization;
using System.Text;

namespace Sls.Domain;

/// <summary>
/// One SCRA check with the Department of Defense (Q-105, docs/02-data-model.md "SCRA check"): a request file of borrowers
/// for DMDC and, once loaded, what came back. Like HELMS's SCRACERT / SCRARETURN.
/// </summary>
public class ScraCheck : AuditableEntity
{
    public int ScraCheckId { get; set; }
    public DateOnly StatusDate { get; set; }
    public int PersonCount { get; set; }
    public int FileCount { get; set; }
    public string Status { get; set; } = ScraCheckStatuses.Made;
    public DateTime? LastReturnLoadedAtUtc { get; set; }
    public List<ScraCheckPerson> People { get; set; } = [];
}

/// <summary>One person in a check, with DMDC's answer once the return is loaded.</summary>
public class ScraCheckPerson : AuditableEntity
{
    public int ScraCheckPersonId { get; set; }
    public int ScraCheckId { get; set; }
    public ScraCheck ScraCheck { get; set; } = null!;
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public short FileNumber { get; set; }
    public string CustomerRecordId { get; set; } = "";

    public string? Outcome { get; set; }
    public DateTime? ReturnedAtUtc { get; set; }
    public string? ActiveDuty { get; set; }
    public string? LeftActiveDuty { get; set; }
    public string? FutureCallUp { get; set; }
    public DateOnly? ActiveDutyStartDate { get; set; }
    public DateOnly? ActiveDutyEndDate { get; set; }
    public DateOnly? CallUpStartDate { get; set; }
    public DateOnly? CallUpEndDate { get; set; }
    public string? ServiceComponent { get; set; }
    public string? CallUpServiceComponent { get; set; }
    public string? MatchCode { get; set; }
    public string? ErrorCode { get; set; }
    public DateOnly? MatchedOn { get; set; }
    public string? CertificateId { get; set; }
}

public static class ScraCheckStatuses
{
    /// <summary>Made: the request files can be downloaded. Returned: a return file has been loaded; no more downloads.</summary>
    public const string Made = "MADE", Returned = "RETURNED";
    public static readonly string[] All = [Made, Returned];
}

public static class ScraOutcomes
{
    public const string Military = "MILITARY", None = "NONE", Unknown = "UNKNOWN", Error = "ERROR";
    public static readonly string[] All = [Military, None, Unknown, Error];
}

/// <summary>What one request record carries.</summary>
public sealed record ScraRequestRecord(string Ssn, DateOnly? DateOfBirth, string LastName, string FirstName, string CustomerRecordId,
    DateOnly StatusDate, string? MiddleInitial);

/// <summary>One record of DMDC's return file, as HELMS's copybook SLCFSRT3 lays it out.</summary>
public sealed record ScraReturnRecord(
    string Ssn, string CustomerRecordId, DateOnly? StatusDate, string ActiveDuty, string LeftActiveDuty, string FutureCallUp,
    DateOnly? ActiveDutyEndDate, string MatchCode, string ErrorCode, DateOnly? MatchedOn, DateOnly? ActiveDutyStartDate,
    DateOnly? CallUpStartDate, DateOnly? CallUpEndDate, string ServiceComponent, string CallUpServiceComponent, string CertificateId)
{
    /// <summary>As HELMS's SLBSRRET decided it: an error code other than 9, any Y, or NNN / ZZZ.</summary>
    public string Outcome
    {
        get
        {
            if (ErrorCode != ScraFiles.NoError) return ScraOutcomes.Error;
            var flags = ActiveDuty + LeftActiveDuty + FutureCallUp;
            if (flags.Contains('Y')) return ScraOutcomes.Military;
            return flags is "NNN" or "ZZZ" ? ScraOutcomes.None : ScraOutcomes.Unknown;
        }
    }
}

/// <summary>
/// The fixed-width DMDC SCRA files (docs/02-data-model.md "Request file" / "Return file"), as HELMS's copybooks SLCFSRQ3
/// (request, 119 characters) and SLCFSRT3 (return, 184 characters) lay them out.
/// </summary>
public static class ScraFiles
{
    public const int RequestLength = 119;
    public const int ReturnLength = 184;
    public const string EndOfFile = "EOF";
    public const string NoError = "9";

    /// <summary>SCRA + the check number (6 digits) + - + account number: matches a return record back without an SSN.</summary>
    public static string CustomerRecordId(int checkId, string accountNumber) =>
        $"SCRA{checkId.ToString("D6", CultureInfo.InvariantCulture)}-{accountNumber}";

    public static string RequestLine(ScraRequestRecord r)
    {
        if (r.Ssn.Length != 9 || !r.Ssn.All(char.IsAsciiDigit)) throw new ArgumentException("An SSN must be 9 digits.", nameof(r));
        var line = r.Ssn
            + (r.DateOfBirth is { } dob ? Date(dob) : new string(' ', 8))
            + Field(Name(r.LastName), 26)
            + Field(Name(r.FirstName), 20)
            + Field(r.CustomerRecordId, 28)
            + Date(r.StatusDate)
            + Field(Name(r.MiddleInitial ?? ""), 20);
        return line;
    }

    /// <summary>Nothing, for an EOF line or a blank one; throws FormatException for a line that's too short.</summary>
    public static ScraReturnRecord? ReadReturnLine(string line)
    {
        if (line.Trim().Length == 0 || line.StartsWith(EndOfFile, StringComparison.Ordinal)) return null;
        if (line.Length < 113) throw new FormatException($"The line is {line.Length} characters long; a return record is {ReturnLength}.");
        line = line.PadRight(ReturnLength);
        string At(int position, int length) => line.Substring(position - 1, length).Trim(); // positions are 1-based, as in the copybook
        return new ScraReturnRecord(
            Ssn: At(1, 9), CustomerRecordId: At(64, 28), StatusDate: ReadDate(At(92, 8)),
            ActiveDuty: At(101, 1), LeftActiveDuty: At(102, 1), FutureCallUp: At(103, 1), ActiveDutyEndDate: ReadDate(At(104, 8)),
            MatchCode: At(112, 1), ErrorCode: At(113, 1), MatchedOn: ReadDate(At(114, 8)), ActiveDutyStartDate: ReadDate(At(122, 8)),
            CallUpStartDate: ReadDate(At(130, 8)), CallUpEndDate: ReadDate(At(138, 8)),
            ServiceComponent: At(146, 2), CallUpServiceComponent: At(148, 2), CertificateId: At(170, 15));
    }

    /// <summary>Upper case A–Z (É → E), keeping spaces, hyphens and apostrophes.</summary>
    public static string Name(string value)
    {
        var plain = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in plain)
        {
            var u = char.ToUpperInvariant(c);
            if (u is >= 'A' and <= 'Z' or ' ' or '-' or '\'') sb.Append(u);
        }
        return sb.ToString().Trim();
    }

    private static string Field(string value, int length) => value.Length >= length ? value[..length] : value.PadRight(length);

    private static string Date(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static DateOnly? ReadDate(string value) =>
        DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
