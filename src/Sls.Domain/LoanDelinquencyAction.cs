namespace Sls.Domain;

/// <summary>One late-schedule step that fired on a loan. Fires once per missed due date.</summary>
public class LoanDelinquencyAction : AuditableEntity
{
    public int LoanDelinquencyActionId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int DelinquencyStepId { get; set; }
    public LoanProgramDelinquencyStep DelinquencyStep { get; set; } = null!;

    public string ActionCode { get; set; } = "";      // copied from the step
    public DateOnly DelinquencyDueDate { get; set; }  // loan's NextPaymentDueDate when triggered
    public int DaysLateWhenTriggered { get; set; }
    public DateOnly TriggeredDate { get; set; }

    public string Status { get; set; } = DelinquencyActionStatuses.Pending;
    public DateOnly? CompletedDate { get; set; }
    public int? CompletedByUserId { get; set; }
    public string? Outcome { get; set; }
    public decimal? LateFeeAmount { get; set; }
    public string? Notes { get; set; }
}
