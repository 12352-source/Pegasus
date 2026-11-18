namespace Sls.Domain;

/// <summary>
/// The SCRA benefit on one loan, recorded when the servicemember asks (docs/02-data-model.md, "SCRA benefit on a loan", Q-92, Q-152). While it is
/// in effect, a missed payment due within its dates is not charged a late fee. A DMDC check doesn't start it (Q-105). Never deleted: one entered by
/// mistake is cancelled.
/// </summary>
public class LoanScraBenefit : AuditableEntity
{
    public int LoanScraBenefitId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>When the benefit starts (when active duty began). After the loan's open date. Fixed once added.</summary>
    public DateOnly StartDate { get; set; }
    /// <summary>Empty = still in effect.</summary>
    public DateOnly? EndDate { get; set; }
    /// <summary>When the servicemember's written request arrived.</summary>
    public DateOnly RequestedDate { get; set; }
    public string? Note { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
}

public static class ScraBenefitRules
{
    /// <summary>Whether <paramref name="date"/> is within one of the benefits (start through end, or onward when there is no end).</summary>
    public static bool Covers(IEnumerable<(DateOnly Start, DateOnly? End)> benefits, DateOnly date) =>
        benefits.Any(b => date >= b.Start && (b.End is null || date <= b.End));

    /// <summary>Whether two benefits' dates share a day.</summary>
    public static bool Overlap((DateOnly Start, DateOnly? End) a, (DateOnly Start, DateOnly? End) b) =>
        a.Start <= (b.End ?? DateOnly.MaxValue) && b.Start <= (a.End ?? DateOnly.MaxValue);
}
