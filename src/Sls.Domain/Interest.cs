namespace Sls.Domain;

/// <summary>One day of interest on one loan, and how it was worked out (Q-60).</summary>
[NotAudited]
public class LoanDailyInterest : AuditableEntity
{
    public long LoanDailyInterestId { get; set; }
    public int LoanId { get; set; }
    public DateOnly InterestDate { get; set; }
    public decimal PrincipalBalance { get; set; }
    public decimal AnnualRate { get; set; }           // percent, after any ACH discount
    public short DaysInYear { get; set; }
    public decimal InterestAmount { get; set; }       // rounded to the cent (Q-29)
    public int? AccrualRunId { get; set; }            // null when payment posting wrote it
}

/// <summary>One run of the nightly interest job.</summary>
[NotAudited]
public class AccrualRun : AuditableEntity
{
    public int AccrualRunId { get; set; }
    public DateOnly AsOfDate { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int LoanCount { get; set; }
    public int FailedCount { get; set; }
    public decimal TotalInterest { get; set; }
}
