namespace Sls.Domain;

/// <summary>A system allowed to call the Loan Load API. Only a hash of its key is stored.</summary>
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
