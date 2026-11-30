namespace Sls.Domain;

public class Loan : AuditableEntity
{
    public int LoanId { get; set; }

    /// <summary>8 digits: 7-digit counter + Luhn check digit. Assigned by this system.</summary>
    public string LoanNumber { get; set; } = "";
    /// <summary>The agency that sent the loan (R-29): its API key's agency code.</summary>
    public string SourceAgencyCode { get; set; } = "";
    public string SourceLoanId { get; set; } = "";    // the agency's ID for it; stops double loads
    /// <summary>Optional (R-31): the agency's account number for the loan. Unique within the agency.</summary>
    public string? SourceAccountNumber { get; set; }

    public int LenderId { get; set; }                 // always the program's lender (composite FK)
    public Lender Lender { get; set; } = null!;
    public string LoanTypeCode { get; set; } = "";
    public LoanProgram Program { get; set; } = null!;

    public string LoanStatus { get; set; } = LoanStatuses.Active;
    public DateOnly LoanStatusDate { get; set; }
    public decimal OriginalPrincipalAmount { get; set; }
    /// <summary>The month the grant or scholarship starts (R-122), kept as the first day of that month. Required only where the program says so.</summary>
    public DateOnly? AcademicPeriodStart { get; set; }
    /// <summary>The month the grant or scholarship ends, kept as the first day of that month. Not before the start.</summary>
    public DateOnly? AcademicPeriodEnd { get; set; }
    public DateOnly LoanOpenDate { get; set; }
    public DateOnly? LoanClosedDate { get; set; }

    public decimal PrincipalBalance { get; set; }
    public DateOnly InterestStartDate { get; set; }
    public string RateType { get; set; } = RateTypes.Fixed;
    public decimal CurrentInterestRate { get; set; }  // after any ACH discount
    public Guid? VariableRateScheduleId { get; set; }
    public VariableRateSchedule? VariableRateSchedule { get; set; }

    [NotAudited] public decimal InterestAccrued { get; set; }   // in cents; explained by LoanDailyInterest rows (Q-60, Q-29)
    public decimal InterestPaid { get; set; }
    [NotAudited] public DateOnly? LastAccrualDate { get; set; }
    public DateOnly? DateLastPaid { get; set; }
    /// <summary>Late fees owed now (assessed − paid − waived).</summary>
    public decimal LateFeesOwed => LateFeeAssessed - LateFeePaid - LateFeeWaived;
    /// <summary>Returned payment and skip tracing fees owed now (each balance is assessed − paid − waived; Q-138). Not stored: worked out from the six columns.</summary>
    public decimal OtherFeesOwed => ReturnedFeeAssessed - ReturnedFeePaid - ReturnedFeeWaived + SkipTraceFeeAssessed - SkipTraceFeePaid - SkipTraceFeeWaived;
    /// <summary>Every fee owed now: what a payment pays first, so the bill, the payoff and the term plan count it all.</summary>
    public decimal AllFeesOwed => LateFeesOwed + OtherFeesOwed;
    public decimal LateFeeAssessed { get; set; }
    public decimal LateFeePaid { get; set; }
    /// <summary>Late fees staff have waived (Q-34, Q-113): the late fee balance is assessed − paid − waived. Changes only through a FEEWAIVE journal row.</summary>
    public decimal LateFeeWaived { get; set; }
    /// <summary>The returned payment fee balance, separate from late fees (Q-138): assessed − paid − waived. Changes only through the fee, payment and waiver services.</summary>
    public decimal ReturnedFeeAssessed { get; set; }
    public decimal ReturnedFeePaid { get; set; }
    public decimal ReturnedFeeWaived { get; set; }
    /// <summary>The skip tracing fee balance (Q-138), the same way.</summary>
    public decimal SkipTraceFeeAssessed { get; set; }
    public decimal SkipTraceFeePaid { get; set; }
    public decimal SkipTraceFeeWaived { get; set; }

    // Due date tracking (docs/02-data-model.md, "Due date rules").
    public DateOnly? NextPaymentDueDate { get; set; }   // empty while DEFERRED (R-76)
    public byte? PaymentDueDay { get; set; }          // 1-28 only; empty while DEFERRED
    /// <summary>On a DEFERRED loan: the day repayment is to start (R-77, Q-131). Sent with the loan, or the load date plus the program's default months.</summary>
    public DateOnly? RepaymentTriggerDate { get; set; }
    public decimal PartialPaymentAmount { get; set; } // only for advancing the due date; money is never held
    public int DaysPastDue { get; set; }
    public decimal AmountPastDue { get; set; }
    public DateOnly? DateOfFirstDelinquency { get; set; }

    public int? CurrentPaymentTermId { get; set; }
    public PaymentTerm? CurrentPaymentTerm { get; set; }

    public string PaymentMethod { get; set; } = PaymentMethods.PaperBill;
    public string? AchRoutingNumber { get; set; }
    [Sensitive] public byte[]? AchAccountNumber { get; set; } // encrypted
    /// <summary>Checking or savings (<see cref="BankAccountTypes"/>): it decides the ACH entry's transaction code. Default Checking.</summary>
    public string AchAccountType { get; set; } = BankAccountTypes.Checking;
    /// <summary>The discount taken off CurrentInterestRate at ACH sign-up; put back when they leave (Q-13).</summary>
    public decimal AchRateDiscountApplied { get; set; }

    /// <summary>Billed with these loans (Q-96). While set, the payment method and bank details follow the group's.</summary>
    public int? BillingGroupId { get; set; }
    public BillingGroup? BillingGroup { get; set; }

    public List<LoanParty> Parties { get; set; } = [];
    public List<PaymentTerm> PaymentTerms { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
    public List<LoanDelinquencyAction> DelinquencyActions { get; set; } = [];
    public List<LoanDeferment> Deferments { get; set; } = [];
    public List<LoanCreditReportHistory> CreditReportHistory { get; set; } = [];
}

/// <summary>Links a loan to its borrower (1), cosigner (0-1) and references (0-3).</summary>
public class LoanParty : AuditableEntity
{
    public int LoanPartyId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;

    public string Role { get; set; } = PartyRoles.Borrower;   // printed on letters
    public byte Sequence { get; set; } = 1;                    // 1 for B/C, 1-3 for R
    public string? Metro2EcoaCode { get; set; }

    /// <summary>The person's identity theft claim covers this loan (Q-78). Matters only while it's claimed or confirmed.</summary>
    public bool IdentityTheftAffected { get; set; }
}

public class PaymentTerm : AuditableEntity
{
    public int PaymentTermId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;

    public decimal ExpectedPaymentAmount { get; set; }
    public int NumberOfPayments { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public DateOnly FirstPaymentDueDate { get; set; }
    /// <summary>A step of a reduced-payment plan the borrower asked for (R-97): may be below the program's minimum payment. Fixed once added.</summary>
    public bool IsReducedPayment { get; set; }

    // The whole remaining schedule when this term was saved, for its Loan Repayment Disclosure (Q-88). Set by the system.
    public decimal? AnnualPercentageRate { get; set; }   // percent
    public decimal? AmountFinanced { get; set; }
    public decimal? FinanceCharge { get; set; }
    public decimal? TotalOfPayments { get; set; }
    public int? NumberOfPaymentsLeft { get; set; }
    public decimal? FinalPaymentAmount { get; set; }
    public DateOnly? FinalPaymentDueDate { get; set; }
    public string? DisclosureStatus { get; set; }
}

/// <summary>
/// A payment application code (Q-91), chosen when a payment is posted: which balance the money goes to, and
/// whether the payment moves the due date. A payment without one is applied the standard way and moves it.
/// </summary>
public class PaymentApplicationCode : AuditableEntity
{
    public string ApplicationCode { get; set; } = "";
    public string Description { get; set; } = "";
    public string ApplicationMethod { get; set; } = ApplicationMethods.Standard;
    public bool AdvancesDueDate { get; set; } = true;
    /// <summary>Marks a forgiveness code (R-120): its payments are non-cash and are what the year-end 1099 processing counts (R-125).</summary>
    public bool IsForgiveness { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A posted payment. Reversed, never deleted.</summary>
public class Payment : AuditableEntity
{
    public int PaymentId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;

    // Applied in this order: late fee, returned payment fee, skip tracing fee, interest, principal (Q-138).
    public decimal InterestAmount { get; set; }
    public decimal LateFeeAmount { get; set; }
    /// <summary>The parts applied to the returned payment fee and skip tracing fee balances (Q-138). A reversal puts them back.</summary>
    public decimal ReturnedFeeAmount { get; set; }
    public decimal SkipTraceFeeAmount { get; set; }
    public decimal PrincipalAmount { get; set; }
    public decimal TotalAmount { get; private set; }  // computed by the database

    public DateOnly EffectiveDate { get; set; }
    public DateOnly ProcessedDate { get; set; }
    public string PaymentSource { get; set; } = PaymentSources.Check;
    public bool IsReversed { get; set; }
    /// <summary>For a reversed ACH payment the bank returned: the Nacha return code, e.g. R01 (R-112).</summary>
    public string? AchReturnCode { get; set; }
    /// <summary>Why it was reversed (Q-137): see <see cref="ReversalReasons"/>. Empty on a payment not reversed, or reversed before reasons were asked for.</summary>
    public string? ReversalReason { get; set; }

    // How the money is applied (Q-91). Copied from the code when posted, so reapplying it later (after a
    // backdated payment or a reversal) does the same thing even if the code is changed.
    public string? ApplicationCode { get; set; }          // null = standard
    public PaymentApplicationCode? Code { get; set; }
    public string ApplicationMethod { get; set; } = ApplicationMethods.Standard;
    public bool AdvancesDueDate { get; set; } = true;
    /// <summary>Copied from the payment code when posted (R-120): this payment is a forgiveness. It is non-cash, and it is not a payment by the borrower (it doesn't set the date last paid or appear on a bill).</summary>
    public bool IsForgiveness { get; set; }

    /// <summary>Set when this is one loan's piece of a billing group payment (Q-96). Reversed only with the whole group payment.</summary>
    public int? GroupPaymentId { get; set; }
    public GroupPayment? GroupPayment { get; set; }

    // What this payment did to the due date, so a reversal can undo it exactly.
    public int MonthsAdvanced { get; set; }
    public DateOnly? DueDateBefore { get; set; }
    public DateOnly? DueDateAfter { get; set; }
    public decimal PartialBefore { get; set; }
    public decimal PartialAfter { get; set; }
}
