namespace Sls.Domain;

/// <summary>A loan type. Each program belongs to exactly one lender.</summary>
public class LoanProgram : AuditableEntity
{
    public string LoanTypeCode { get; set; } = "";
    public string LoanProgramName { get; set; } = "";
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;

    public decimal MinimumPaymentAmount { get; set; }
    public int MaximumRepaymentTermMonths { get; set; }
    public string RateType { get; set; } = RateTypes.Fixed;

    // The rate loans get when they're loaded (Q-58): a fixed rate, or a variable rate schedule.
    // Each loan copies it, so changing these later affects new loans only.
    /// <summary>Annual percent (5.125 = 5.125%). Fixed programs only.</summary>
    public decimal? FixedInterestRate { get; set; }
    /// <summary>Variable programs only.</summary>
    public Guid? VariableRateScheduleId { get; set; }
    public VariableRateSchedule? VariableRateSchedule { get; set; }

    public bool ZeroRateAllowed { get; set; }
    public int DaysToFirstPayment { get; set; }

    public string LateFeeType { get; set; } = LateFeeTypes.None;
    /// <summary>Dollars when LateFeeType is F; percent of the scheduled payment when P.</summary>
    public decimal LateFeeValue { get; set; }
    public decimal? LateFeeMinimum { get; set; }
    public decimal? LateFeeMaximum { get; set; }
    /// <summary>The most late fees the program may ever charge on one loan (Q-113a). Empty = no cap.</summary>
    public decimal? LateFeeLifetimeMaximum { get; set; }
    /// <summary>Returned payment fee (R-86, Q-137): off by default until Compliance answers. Fixed amount, cut to the maximum when there is one.</summary>
    public bool ReturnedPaymentFeeEnabled { get; set; }
    public decimal ReturnedPaymentFeeAmount { get; set; }
    public decimal? ReturnedPaymentFeeMaximum { get; set; }
    /// <summary>Skip tracing fee (R-87, Q-139), the same way.</summary>
    public bool SkipTraceFeeEnabled { get; set; }
    public decimal SkipTraceFeeAmount { get; set; }
    public decimal? SkipTraceFeeMaximum { get; set; }
    /// <summary>Late fees and late-schedule actions start only when more than this is past due (Q-111). 0 = any amount.</summary>
    public decimal MinimumPastDueAmount { get; set; }

    /// <summary>Percent of the scheduled payment that counts as paying a month (90 = 90%).</summary>
    public decimal OnTimePaymentPercent { get; set; } = 100m;

    /// <summary>When ACH borrowers are debited (R-25): 0 = on the due date, else this many days before it.</summary>
    public byte AchDebitDaysBeforeDue { get; set; }

    /// <summary>How many days before each due date its monthly bill is made (Q-97): 1 to 25.</summary>
    public byte BillDaysBeforeDue { get; set; } = BillRules.DefaultBillDaysBeforeDue;

    /// <summary>
    /// The Loan Repayment Disclosure template (a CorrespondenceTemplate on the letter channel, Q-89). It's the program's, not the
    /// lender's (2026-11-17): programs of one lender can need different legal wording.
    /// </summary>
    public string? DisclosureTemplateCode { get; set; }
    /// <summary>Printed in the repayment disclosure's "Additional repayment terms" box (Q-89).</summary>
    public string? DisclosureRepaymentTerms { get; set; }
    /// <summary>Printed in the repayment disclosure's "Additional loan information / notices" box (Q-89).</summary>
    public string? DisclosureNotices { get; set; }
    /// <summary>
    /// The email template (channel E) sent to the borrower with the repayment disclosure when a deferred loan's pending terms are made, a number of
    /// days before its deferment ends (Q-131, 2026-11-18). Empty = no email.
    /// </summary>
    public string? RepaymentNoticeEmailTemplateCode { get; set; }

    /// <summary>The one deferment type loans of this program load into, or empty to load straight into repayment (R-76, 2026-11-18). Must be an allowed type. New loans only.</summary>
    public string? LoadsIntoDefermentTypeCode { get; set; }
    /// <summary>For a loan that loads deferred without a repayment date: how many months after loading repayment starts (Q-131 a).</summary>
    public int? DefaultDefermentMonths { get; set; }

    /// <summary>How this program's loans are forgiven (R-117): none, a fixed amount, a percentage of the original amount, or a service obligation (teaching, medical or another service). One method per program.</summary>
    public string ForgivenessMethod { get; set; } = ForgivenessMethods.None;
    /// <summary>Whether the program's loans must have an academic period start and end (R-122). Where off, the period is optional and the load API doesn't require it.</summary>
    public bool AcademicPeriodRequired { get; set; }
    /// <summary>The payment code (one marked as a forgiveness code) the program's forgiveness is posted with (R-120, R-123). Needed once the program forgives by anything but none.</summary>
    public string? ForgivenessPaymentCode { get; set; }
    /// <summary>What is refunded when a stopped loan's service is completed (R-103c): A all payments, F only the part forgiven. Needed once a program has a service duty.</summary>
    public string? RefundBasis { get; set; }
    /// <summary>Whether collection costs and fees the borrower paid are refunded too (R-103c). Default no.</summary>
    public bool RefundFees { get; set; }
    /// <summary>Whether the term's end date moves out by the length of a stop (R-103f). Default yes.</summary>
    public bool StopPausesTerm { get; set; } = true;

    public bool ReportToCreditBureaus { get; set; }
    public string? Metro2PortfolioType { get; set; }
    public string? Metro2AccountType { get; set; }

    public List<LoanProgramDelinquencyStep> DelinquencySteps { get; set; } = [];
    public List<LoanProgramDefermentType> AllowedDefermentTypes { get; set; } = [];
}

/// <summary>One line of a program's late schedule: at N days late, take an action.</summary>
public class LoanProgramDelinquencyStep : AuditableEntity
{
    public int DelinquencyStepId { get; set; }
    public string LoanTypeCode { get; set; } = "";
    public LoanProgram Program { get; set; } = null!;

    public int DaysLate { get; set; }
    public string ActionCode { get; set; } = "";
    public string? TemplateCode { get; set; }         // for EMAIL / LETTER
    public bool IsActive { get; set; } = true;
}
