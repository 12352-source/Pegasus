namespace Sls.Domain;

/// <summary>Where a forgiveness batch is (R-123, docs/02 "Forgiveness methods, the query, batches and reversal").</summary>
public static class ForgivenessBatchStatuses
{
    /// <summary>A list saved from the query and shown as a preview. Nothing has been forgiven.</summary>
    public const string Saved = "SAVED";
    /// <summary>Submitted by a person: the nightly job will post exactly this list.</summary>
    public const string Submitted = "SUBMITTED";
    /// <summary>The nightly job is posting it.</summary>
    public const string Posting = "POSTING";
    public const string Posted = "POSTED";
    public const string Reversed = "REVERSED";
    /// <summary>A saved list that was thrown away before it was submitted. Kept, never deleted.</summary>
    public const string Discarded = "DISCARDED";
    public static readonly string[] All = [Saved, Submitted, Posting, Posted, Reversed, Discarded];
}

public static class ForgivenessBatchLoanStatuses
{
    public const string Pending = "PENDING", Posted = "POSTED", Skipped = "SKIPPED", Reversed = "REVERSED";
    public static readonly string[] All = [Pending, Posted, Skipped, Reversed];
}

/// <summary>
/// One submitted-or-saved list of loans to forgive (R-123). A batch is for one loan program, so one method: a fixed amount for every loan, or a percentage of each
/// loan's original principal amount. The list is saved when it is made and never re-queried: the nightly job posts exactly these rows.
/// </summary>
public class ForgivenessBatch : AuditableEntity
{
    public int ForgivenessBatchId { get; set; }
    public string LoanTypeCode { get; set; } = "";
    public LoanProgram Program { get; set; } = null!;
    /// <summary><see cref="ForgivenessMethods.Fixed"/> or <see cref="ForgivenessMethods.Percent"/>, copied from the program when saved.</summary>
    public string Method { get; set; } = ForgivenessMethods.Fixed;
    /// <summary>For a percentage batch: percent of each loan's original principal amount (10 = 10%).</summary>
    public decimal? Percent { get; set; }
    /// <summary>For a fixed batch: the same amount for every loan.</summary>
    public decimal? AmountPerLoan { get; set; }
    /// <summary>What the query was filtered by, in words, so the log shows it.</summary>
    public string FilterText { get; set; } = "";
    public string Status { get; set; } = ForgivenessBatchStatuses.Saved;
    /// <summary>Loans that will be forgiven (the rows still pending) and their total. Skipped rows are not counted.</summary>
    public int LoanCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string? Reason { get; set; }
    public int? SubmittedByUserId { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime? PostedAtUtc { get; set; }
    public int? DiscardedByUserId { get; set; }
    public DateTime? DiscardedAtUtc { get; set; }
    public int? ReversedByUserId { get; set; }
    public DateTime? ReversedAtUtc { get; set; }
    public string? ReversalReason { get; set; }

    public List<ForgivenessBatchLoan> Loans { get; set; } = [];
}

/// <summary>One loan on a batch's saved list.</summary>
public class ForgivenessBatchLoan : AuditableEntity
{
    public int ForgivenessBatchLoanId { get; set; }
    public int ForgivenessBatchId { get; set; }
    public ForgivenessBatch Batch { get; set; } = null!;
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>The loan's current balance when the list was saved, for the preview.</summary>
    public decimal BalanceAtSave { get; set; }
    /// <summary>What will be forgiven. 0 for a skipped row.</summary>
    public decimal PlannedAmount { get; set; }
    public string Status { get; set; } = ForgivenessBatchLoanStatuses.Pending;
    /// <summary>Why a row is skipped (for example "Paid off since the list was saved").</summary>
    public string? SkipReason { get; set; }
    /// <summary>A remark on a row that will be forgiven (for example "Reduced to the current balance").</summary>
    public string? Note { get; set; }
    /// <summary>The forgiveness payment, once the nightly job has posted it.</summary>
    public int? PaymentId { get; set; }
    public Payment? Payment { get; set; }
}
