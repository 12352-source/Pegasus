namespace Sls.Domain;

/// <summary>
/// A kind of deferment (docs/02-data-model.md, "Deferments after repayment has begun, and deferment types", R-81, Q-134). A control table
/// administrators maintain, like payment codes: in-school, forbearance, military, medical, unemployment. Interest accrues under every type
/// and is never capitalized; no type has a maximum length (2026-11-18).
/// </summary>
public class DefermentType : AuditableEntity
{
    public string DefermentTypeCode { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Off = can't be chosen for new deferments; old ones keep it.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>On for a type like forbearance: granting it takes <c>LoanDeferment › Is Restricted Type</c> = U, so a site can give it to managers only.</summary>
    public bool RequiresSpecialPermission { get; set; }
    /// <summary>
    /// That many days before a deferment of this type ends, the nightly batch makes the pending repayment terms and sends the repayment
    /// disclosure (R-77, Q-131 g). 0 = on the day it ends. The batch itself is built in the next slice.
    /// </summary>
    public int PendingTermsDaysBefore { get; set; }
}

/// <summary>A deferment type a loan program allows: staff can only put a loan into a type its program allows (R-80).</summary>
public class LoanProgramDefermentType : AuditableEntity
{
    public string LoanTypeCode { get; set; } = "";
    public LoanProgram Program { get; set; } = null!;
    public string DefermentTypeCode { get; set; } = "";
    public DefermentType DefermentType { get; set; } = null!;
}

/// <summary>
/// One period a loan is deferred. Never deleted: one entered by mistake is cancelled. A loan that loads deferred (R-76) starts its first
/// deferment on its interest start date.
/// </summary>
public class LoanDeferment : AuditableEntity
{
    public int LoanDefermentId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public string DefermentTypeCode { get; set; } = "";
    public DefermentType DefermentType { get; set; } = null!;

    public DateOnly StartDate { get; set; }
    /// <summary>The day the deferment is to end; repayment starts the next day. Always set (2026-11-18). Moving it needs <c>End Date</c> = U.</summary>
    public DateOnly ExpectedEndDate { get; set; }
    /// <summary>The day it actually ended; empty while open.</summary>
    public DateOnly? EndDate { get; set; }
    public string Status { get; set; } = DefermentStatuses.Open;
    /// <summary>Copied from the type when the deferment is granted: it needed the restricted-type permission.</summary>
    public bool IsRestrictedType { get; set; }
    /// <summary>
    /// The loan was behind (past due) when the deferment was granted (Q-135 b, 2026-11-19). Granting such a deferment takes <c>Is Granted While Past Due</c> = U.
    /// The loan comes out of the deferment with no missed installments and no delinquency counted.
    /// </summary>
    public bool IsGrantedWhilePastDue { get; set; }
    /// <summary>The start date is before the day it was granted (Q-135). Granting such a deferment takes <c>Is Back Dated</c> = U.</summary>
    public bool IsBackDated { get; set; }
    /// <summary>Late fees waived when the deferment was granted, because the person asked for it (Q-135 b). 0 = none.</summary>
    public decimal LateFeesWaived { get; set; }
    public string? Note { get; set; }

    // What the loan looked like before it was deferred, so "undo" can put it back exactly (a loan that was in repayment; empty for one loaded deferred).
    public DateOnly? PriorNextPaymentDueDate { get; set; }
    public decimal PriorPartialPaymentAmount { get; set; }
    public int? PriorCurrentPaymentTermId { get; set; }
    /// <summary>The number of payments each term had before they were cut back: "termId=count;termId=count".</summary>
    public string? PriorTermCounts { get; set; }
}

public static class DefermentStatuses
{
    public const string Open = "OPEN", Ended = "ENDED", Cancelled = "CANCELLED";
    public static readonly string[] All = [Open, Ended, Cancelled];
}

public static class DefermentRules
{
    /// <summary>
    /// The day repayment starts for a loan that loads deferred (R-77, Q-131 a): the date the sender gave, or the load date plus the program's
    /// default length in months. The day after a deferment ends is when repayment starts.
    /// </summary>
    public static DateOnly RepaymentTriggerDate(DateOnly? sent, DateOnly loadDate, int? defaultMonths) =>
        sent ?? loadDate.AddMonths(defaultMonths ?? 0);

    /// <summary>The first day of repayment after a deferment that ends on <paramref name="endDate"/>.</summary>
    public static DateOnly RepaymentStarts(DateOnly endDate) => endDate.AddDays(1);
}

public static class PendingTerms
{
    /// <summary>
    /// The day a deferred loan's pending terms can first fall due: the start of its open deferment (a loan loaded deferred: its interest start date).
    /// Terms with an earlier first due date were in force before the deferment and are kept as history.
    /// </summary>
    public static DateOnly From(Loan loan) =>
        loan.Deferments.Where(d => d.Status == DefermentStatuses.Open).Select(d => (DateOnly?)d.StartDate).Max() ?? loan.InterestStartDate;

    public static bool IsPending(Loan loan, PaymentTerm term) => term.FirstPaymentDueDate >= From(loan);

    /// <summary>The first due date of the loan's pending terms; null if it has none.</summary>
    public static DateOnly? FirstDue(Loan loan, IEnumerable<PaymentTerm> terms)
    {
        var from = From(loan);
        return terms.Where(t => t.FirstPaymentDueDate >= from).Select(t => (DateOnly?)t.FirstPaymentDueDate).Min();
    }
}
