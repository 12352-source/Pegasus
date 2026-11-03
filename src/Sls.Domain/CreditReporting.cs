namespace Sls.Domain;

/// <summary>
/// What was reported to the bureaus for one loan in one monthly cycle. Never edited once
/// reported; at least the latest 24 months are always kept.
/// </summary>
public class LoanCreditReportHistory : AuditableEntity
{
    public int LoanCreditReportHistoryId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;

    public DateOnly ReportingMonth { get; set; }      // first day of the month
    public DateOnly DateOfAccountInformation { get; set; }
    public string AccountStatusCode { get; set; } = "";
    public string? PaymentRating { get; set; }
    public string PaymentHistoryProfile { get; set; } = ""; // 24 chars, most recent first
    public decimal CurrentBalance { get; set; }
    public decimal AmountPastDue { get; set; }
    public decimal ScheduledMonthlyPayment { get; set; }
    public decimal ActualPaymentAmount { get; set; }
    public DateOnly? DateOfFirstDelinquency { get; set; }
    public DateOnly? DateOfLastPayment { get; set; }
    public string? SpecialCommentCode { get; set; }
    public string? ComplianceConditionCode { get; set; }
    public string? ConsumerInformationIndicator { get; set; }

    public int? Metro2FileId { get; set; }
    public Metro2File? Metro2File { get; set; }
}

/// <summary>A Metro 2 file built for one lender and reporting month.</summary>
public class Metro2File : AuditableEntity
{
    public int Metro2FileId { get; set; }
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;

    public DateOnly ReportingMonth { get; set; }
    public string CycleNumber { get; set; } = "";
    public int RecordCount { get; set; }
    public string Status { get; set; } = Metro2FileStatuses.Built;
}
