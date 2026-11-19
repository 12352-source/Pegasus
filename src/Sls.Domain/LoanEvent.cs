namespace Sls.Domain;

/// <summary>
/// One milestone in a loan's life, shown on the Timeline tab of the Loans page (docs/02-data-model.md, "LoanEvent", R-83 – R-85, Q-136).
/// It says <i>what happened to the loan</i>, as opposed to the change history (who changed which field) and the transaction journal (balance changes).
/// Written by the service that did the thing, in the same transaction, so a milestone can't be missing or invented. Never edited or deleted: a
/// correction is a new event. Never holds an SSN, driver license or bank account number.
/// </summary>
[NotAudited] // it is itself the record of what happened
public class LoanEvent : AuditableEntity
{
    public long LoanEventId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>The business day it took effect (a back-dated change keeps its own date; when it was written is the standard <c>CreatedAtUtc</c>).</summary>
    public DateOnly EventDate { get; set; }
    public string EventType { get; set; } = "";
    /// <summary>One line staff read.</summary>
    public string Summary { get; set; } = "";
    /// <summary>The facts that belong with it, in plain text.</summary>
    public string? Details { get; set; }
    /// <summary>The term the event is about. No foreign key: a pending term can be deleted (and made again), and its events stay as the record.</summary>
    public int? PaymentTermId { get; set; }
    public int? LoanDefermentId { get; set; }
    public LoanDeferment? LoanDeferment { get; set; }
}

public static class LoanEventTypes
{
    public const string Loaded = "LOADED", TermsGenerated = "TERMS_GENERATED", TermsChanged = "TERMS_CHANGED",
        DefermentBegan = "DEFERMENT_BEGAN", DefermentEnded = "DEFERMENT_ENDED", DefermentMoved = "DEFERMENT_MOVED",
        AchBegan = "ACH_BEGAN", AchEnded = "ACH_ENDED", RateChanged = "RATE_CHANGED", StatusChanged = "STATUS_CHANGED",
        Forgiven = "FORGIVEN", FeeCharged = "FEE_CHARGED", FeeWaived = "FEE_WAIVED", DisclosureSent = "DISCLOSURE_SENT",
        FirstDelinquent = "FIRST_DELINQUENT", CaughtUp = "CAUGHT_UP";

    public static readonly string[] All =
    [
        Loaded, TermsGenerated, TermsChanged, DefermentBegan, DefermentEnded, DefermentMoved, AchBegan, AchEnded, RateChanged, StatusChanged,
        Forgiven, FeeCharged, FeeWaived, DisclosureSent, FirstDelinquent, CaughtUp,
    ];

    /// <summary>What staff see for the type on the Timeline tab.</summary>
    public static string Label(string type) => type switch
    {
        Loaded => "Loaded",
        TermsGenerated => "Terms generated",
        TermsChanged => "Terms changed",
        DefermentBegan => "Deferment began",
        DefermentEnded => "Deferment ended",
        DefermentMoved => "Deferment moved",
        AchBegan => "ACH began",
        AchEnded => "ACH ended",
        RateChanged => "Rate changed",
        StatusChanged => "Status changed",
        Forgiven => "Forgiven",
        FeeCharged => "Fee charged",
        FeeWaived => "Fee waived",
        DisclosureSent => "Disclosure sent",
        FirstDelinquent => "First delinquent",
        CaughtUp => "Caught up",
        _ => type,
    };
}
