namespace Sls.Domain;

/// <summary>
/// A fee other than the late fee: a returned payment fee (an NSF assessment) or a skip tracing fee (docs/02-data-model.md, "LoanFee", R-86 – R-88,
/// Q-137 – Q-139). Each type has its own balance on the loan (Q-138). Written by <c>LoanFeeService</c>, never edited except the waived amount.
/// </summary>
public class LoanFee : AuditableEntity
{
    public int LoanFeeId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>See <see cref="LoanFeeTypes"/>.</summary>
    public string FeeTypeCode { get; set; } = "";
    /// <summary>The program's fixed amount, cut to its maximum.</summary>
    public decimal Amount { get; set; }
    public DateOnly EffectiveDate { get; set; }
    /// <summary>RETURNED: the payment that was returned. One returned payment fee per payment, ever.</summary>
    public int? PaymentId { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>The part staff have waived with a reason (Q-34). A waived fee never becomes chargeable again.</summary>
    public decimal WaivedAmount { get; set; }
}

public static class LoanFeeTypes
{
    public const string Returned = "RETURNED", SkipTrace = "SKIPTRACE";
    public static readonly string[] All = [Returned, SkipTrace];

    public static string Label(string code) => code switch
    {
        Returned => "Returned payment fee",
        SkipTrace => "Skip tracing fee",
        _ => code,
    };
}

/// <summary>
/// One waiver of a <see cref="LoanFee"/> (docs/02-data-model.md, "LoanFee", Q-34). Never deleted; undoing one marks it reversed and the fee comes back.
/// </summary>
public class LoanFeeWaiver : AuditableEntity
{
    public int LoanFeeWaiverId { get; set; }
    public int LoanFeeId { get; set; }
    public LoanFee Fee { get; set; } = null!;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public DateOnly WaivedDate { get; set; }
    public bool IsReversed { get; set; }
    public DateOnly? ReversedDate { get; set; }
    public string? ReversalReason { get; set; }
}
