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
    /// <summary>1 while this firing keeps the step "done" on the loan; 0 once the step is re-armed (Q-86). The row stays as history.</summary>
    public bool CountsAsFired { get; set; } = true;
    /// <summary>How many times it was tried: 1, or 2 after its one retry (Q-87).</summary>
    public byte AttemptCount { get; set; }
}

/// <summary>One person a late-schedule email or letter was meant for, and how it went. Never deleted.</summary>
public class LoanDelinquencyDelivery : AuditableEntity
{
    public int LoanDelinquencyDeliveryId { get; set; }
    public int LoanDelinquencyActionId { get; set; }
    public LoanDelinquencyAction Action { get; set; } = null!;
    public int PersonId { get; set; }
    public string RoleCode { get; set; } = PartyRoles.Borrower;
    /// <summary><see cref="CorrespondenceChannels.Email"/> or <see cref="CorrespondenceChannels.LateLetter"/>.</summary>
    public string Channel { get; set; } = CorrespondenceChannels.Email;
    public string Status { get; set; } = DeliveryStatuses.Sent;
    public string? Detail { get; set; }
    public int? GeneratedLetterId { get; set; }
    public DateTime AttemptedAtUtc { get; set; }
}
