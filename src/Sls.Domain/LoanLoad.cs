namespace Sls.Domain;

/// <summary>A system allowed to call the API (the loan load, and account access, Q-101). Only a hash of its key is stored.</summary>
public class ApiClient : AuditableEntity
{
    public int ApiClientId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The agency this key sends loans for (R-29), copied onto each loan.</summary>
    public string AgencyCode { get; set; } = "";
    public byte[] KeyHash { get; set; } = [];         // SHA-256 of the key
    public string KeyPrefix { get; set; } = "";       // first characters, to tell keys apart
    public bool IsActive { get; set; } = true;
    public DateTime? LastUsedAtUtc { get; set; }

    // What the key may do (Q-101). Account access only ever reaches loans whose SourceAgencyCode is this key's AgencyCode.
    /// <summary>Send new loans (POST /api/v1/loan-loads). On for every key made before Q-101.</summary>
    public bool CanLoadLoans { get; set; } = true;
    /// <summary>Read loans, payoff, the last 10 payments, and the contact details of the people on them.</summary>
    public bool CanViewAccounts { get; set; }
    /// <summary>Change a person's email, mailing address and phones.</summary>
    public bool CanUpdateContact { get; set; }
    /// <summary>Sign a loan up for ACH, change its bank account, or stop ACH, with the borrower's online consent.</summary>
    public bool CanUpdateAch { get; set; }

    /// <summary>
    /// The user the key's account changes are saved and audited as (Q-101), made with the key. Inactive, so it
    /// can't sign in to the website; its saves pass the permission check only for the fields each API call allows.
    /// </summary>
    public int? AppUserId { get; set; }
    public AppUser? AppUser { get; set; }
}

/// <summary>One request to the Loan Load API (the batch log).</summary>
public class LoanLoadBatch : AuditableEntity
{
    public int LoanLoadBatchId { get; set; }
    public string BatchId { get; set; } = "";         // the sender's label; repeats on a retry
    public int ApiClientId { get; set; }
    public ApiClient ApiClient { get; set; } = null!;
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int ReceivedCount { get; set; }
    public int LoadedCount { get; set; }
    public int DuplicateCount { get; set; }
    public int RejectedCount { get; set; }

    public List<LoanLoadResult> Results { get; set; } = [];
}

/// <summary>What happened to one loan in a batch.</summary>
public class LoanLoadResult : AuditableEntity
{
    public int LoanLoadResultId { get; set; }
    public int LoanLoadBatchId { get; set; }
    public LoanLoadBatch Batch { get; set; } = null!;
    public int Position { get; set; }
    public string SourceLoanId { get; set; } = "";
    public string Status { get; set; } = LoanLoadStatuses.Rejected;
    public int? LoanId { get; set; }
    public string? Errors { get; set; }               // "field: message" per line; never the values sent
}

/// <summary>
/// Proof that a borrower agreed online to an ACH change sent through the API (Q-101, NACHA "WEB" entries, Q-73).
/// One row per sign-up, bank change or stop. Never edited or deleted.
/// </summary>
public class LoanAchAuthorization : AuditableEntity
{
    public int LoanAchAuthorizationId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int ApiClientId { get; set; }
    public ApiClient ApiClient { get; set; } = null!;

    public string Action { get; set; } = AchAuthorizationActions.SignUp;
    /// <summary>How the borrower authorized it: always WEB through the API.</summary>
    public string EntryClass { get; set; } = AchEntryClasses.Web;
    /// <summary>When the borrower agreed, as the caller recorded it.</summary>
    public DateTime AuthorizedAtUtc { get; set; }
    /// <summary>The borrower's IP address when they agreed (IPv4 or IPv6).</summary>
    public string? IpAddress { get; set; }
    /// <summary>Which version of the caller's ACH agreement text the borrower accepted.</summary>
    public string? AgreementVersion { get; set; }
    /// <summary>The bank account authorized (null for a stop). Only the last 4 digits; the full number is on the loan, encrypted.</summary>
    public string? RoutingNumber { get; set; }
    public string? AccountLast4 { get; set; }
}

public static class AchAuthorizationActions
{
    public const string SignUp = "SIGNUP", Change = "CHANGE", Stop = "STOP";
    public static readonly string[] All = [SignUp, Change, Stop];
}

/// <summary>
/// "Your email address was changed", owed to a person's previous email address after an API caller changed it (Q-101).
/// Sent by the email sender once it's built (Phase 7); until then the rows wait with SentAtUtc empty.
/// </summary>
public class EmailChangeNotice : AuditableEntity
{
    public int EmailChangeNoticeId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public int ApiClientId { get; set; }
    public ApiClient ApiClient { get; set; } = null!;
    /// <summary>Where the notice goes: the address before the change.</summary>
    public string SendTo { get; set; } = "";
    public DateTime? SentAtUtc { get; set; }
}
