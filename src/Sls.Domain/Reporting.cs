namespace Sls.Domain;

/// <summary>
/// One change to a loan's principal, interest or late fee balance (Q-83, docs/09-reports.md). Only ever
/// added, in the same save as the change it describes. Changes are what the borrower owes: + up, − down.
/// </summary>
[NotAudited] // it is itself the record
public class LoanTransaction : AuditableEntity
{
    public long LoanTransactionId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public string TransactionType { get; set; } = "";
    public decimal PrincipalChange { get; set; }
    public decimal InterestChange { get; set; }
    public decimal LateFeeChange { get; set; }
    /// <summary>Returned payment fee and skip tracing fee balance changes (Q-138). The cash / non-cash check doesn't compare these yet.</summary>
    public decimal ReturnedFeeChange { get; set; }
    public decimal SkipTraceFeeChange { get; set; }
    /// <summary>For FEE rows and the FEEWAIVE rows of a returned payment or skip tracing fee.</summary>
    public int? LoanFeeId { get; set; }
    public LoanFee? LoanFee { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public int? PaymentId { get; set; }
    public Payment? Payment { get; set; }
    public int? AccrualRunId { get; set; }
    public int? LoanDelinquencyActionId { get; set; }
    /// <summary>For LATEFEE and FEEWAIVE rows: the installment's late fee (Q-113).</summary>
    public int? LoanLateFeeId { get; set; }
    public string? Note { get; set; }
}

/// <summary>A loan's balances at the end of a business day, taken by the end-of-day job. Never changed.</summary>
[NotAudited]
public class LoanBalanceSnapshot : AuditableEntity
{
    public DateOnly BusinessDate { get; set; }
    public int LoanId { get; set; }
    public int LenderId { get; set; }
    public decimal PrincipalBalance { get; set; }
    public decimal InterestBalance { get; set; }
    public decimal LateFeeBalance { get; set; }
    /// <summary>The returned payment fee and skip tracing fee balances (Q-138), checked the same way as the late fee balance.</summary>
    public decimal ReturnedFeeBalance { get; set; }
    public decimal SkipTraceFeeBalance { get; set; }

    /// <summary>
    /// The loan's latest journal row these balances include; the next day's check starts after it. Kept per loan
    /// because two loans' saves can finish in a different order than their row numbers, but one loan's can't:
    /// its row version makes a second save that overlapped the first fail.
    /// </summary>
    public long LastLoanTransactionId { get; set; }
}

/// <summary>One end-of-day cash/non-cash check. Saved together with its snapshots and advices.</summary>
[NotAudited]
public class CashNonCashRun : AuditableEntity
{
    public int CashNonCashRunId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateOnly? PreviousBusinessDate { get; set; }
    public DateTime CutoffAtUtc { get; set; }
    public long LastLoanTransactionId { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime CompletedAtUtc { get; set; }
    public bool IsBaseline { get; set; }
    public int LoanCount { get; set; }
    public int AdviceCount { get; set; }
}

/// <summary>A balance the day's transactions don't explain. Should never happen; staff review each one.</summary>
public class CashNonCashAdvice : AuditableEntity
{
    public int CashNonCashAdviceId { get; set; }
    public int CashNonCashRunId { get; set; }
    public CashNonCashRun Run { get; set; } = null!;
    public int LoanId { get; set; }
    public int LenderId { get; set; }
    public string Balance { get; set; } = "";
    public string AdviceType { get; set; } = "";
    public decimal BalanceChange { get; set; }
    public decimal TransactionTotal { get; set; }
    public decimal Difference { get; set; }
    public string Status { get; set; } = AdviceStatuses.Open;
    public string? ReviewNote { get; set; }
    public int? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
}

/// <summary>A system-wide business setting (R-32). Its type and default are defined in code.</summary>
public class SystemSetting : AuditableEntity
{
    public string SettingKey { get; set; } = "";
    public string Value { get; set; } = "";
}
