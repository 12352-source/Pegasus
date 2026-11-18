namespace Sls.Domain;

/// <summary>
/// One late fee per missed installment (Q-113, docs/02-data-model.md "LoanLateFee"). One row for each due date that was charged,
/// unique with the loan, so an installment is never charged twice. Written by the nightly delinquency job.
/// </summary>
public class LoanLateFee : AuditableEntity
{
    public int LoanLateFeeId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>The due date that was missed.</summary>
    public DateOnly InstallmentDueDate { get; set; }
    public int DelinquencyStepId { get; set; }
    public int DaysLateWhenAssessed { get; set; }
    public decimal ScheduledPayment { get; set; }
    /// <summary>The positive partial payment taken off the base: only the oldest missed installment gets it.</summary>
    public decimal PartialDeducted { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal FeeBeforeLimits { get; set; }
    /// <summary>What was charged, after the program's minimum, maximum and lifetime cap. May be 0 when the cap is used up.</summary>
    public decimal FeeAmount { get; set; }
    public DateOnly AssessedDate { get; set; }
    /// <summary>The part of FeeAmount staff have waived (the waivers not reversed). Never makes the fee chargeable again (Q-126e).</summary>
    public decimal WaivedAmount { get; set; }
}

/// <summary>What is past due on a loan, worked out from its schedule (docs/02-data-model.md, "Due date rules", Q-86, Q-111).</summary>
public static class DelinquencyRules
{
    public readonly record struct Missed(DateOnly DueDate, decimal Scheduled);

    /// <param name="Days">Today minus the next due date when that date has passed, else 0.</param>
    /// <param name="Amount">Every missed due date's scheduled payment, less the partial payment, never below 0.</param>
    /// <param name="Missed">The due dates that have passed unpaid, oldest first. The first is the loan's next due date.</param>
    public readonly record struct PastDue(int Days, decimal Amount, IReadOnlyList<Missed> Missed);

    public static PastDue Compute(IDueSchedule schedule, DateOnly nextDue, decimal partial, DateOnly asOf)
    {
        if (nextDue >= asOf) return new(0, 0m, []);
        var missed = new List<Missed>();
        for (var due = nextDue; due < asOf; due = schedule.NextDueAfter(due)) missed.Add(new(due, schedule.AmountDue(due)));
        var amount = Math.Max(0m, missed.Sum(m => m.Scheduled) - Math.Max(0m, partial));
        return new(asOf.DayNumber - nextDue.DayNumber, amount, missed);
    }

    /// <summary>
    /// A loan counts as delinquent only while it owes more than the program's minimum past due amount (Q-111).
    /// At or below it, it is treated like a loan with nothing past due.
    /// </summary>
    public static bool IsDelinquent(PastDue pastDue, decimal minimumPastDueAmount) =>
        pastDue.Days > 0 && pastDue.Amount > minimumPastDueAmount;

    /// <summary>
    /// The first night <paramref name="days"/> reach 30 sets the date (Metro 2, Q-86); it is kept while the loan stays delinquent
    /// and cleared when it isn't (nothing past due, or days below the first late-schedule step).
    /// </summary>
    public static DateOnly? FirstDelinquency(DateOnly? current, bool delinquent, int days, int? firstStepDays, DateOnly today)
    {
        var stillLate = delinquent && days >= (firstStepDays ?? 1);
        if (!stillLate) return null;
        return current ?? (days >= 30 ? today : null);
    }
}

/// <summary>A late fee for one missed installment (Q-113, Q-126, Q-45).</summary>
public static class LateFeeRules
{
    public readonly record struct Fee(decimal Base, decimal BeforeLimits, decimal Charged);

    /// <summary>
    /// <paramref name="scheduled"/> is the installment's scheduled payment; <paramref name="partialDeducted"/> is the positive partial
    /// payment, only for the oldest missed installment. A fixed fee ignores the base. The fee is rounded to the nearest cent,
    /// raised to the program's minimum, cut to its maximum, then cut to what the lifetime cap has left
    /// (<paramref name="countedAgainstCap"/> is the late fees already assessed on the loan, less any waived).
    /// </summary>
    public static Fee Compute(string type, decimal value, decimal? minimum, decimal? maximum, decimal? lifetimeMaximum,
        decimal countedAgainstCap, decimal scheduled, decimal partialDeducted)
    {
        var baseAmount = Math.Max(0m, scheduled - partialDeducted);
        if (type == LateFeeTypes.None) return new(baseAmount, 0m, 0m);
        var before = type == LateFeeTypes.Fixed ? InterestMath.ToCents(value) : InterestMath.ToCents(baseAmount * value / 100m);
        var fee = before;
        if (minimum is { } min) fee = Math.Max(fee, min);
        if (maximum is { } max) fee = Math.Min(fee, max);
        if (lifetimeMaximum is { } cap) fee = Math.Max(0m, Math.Min(fee, cap - countedAgainstCap));
        return new(baseAmount, before, fee);
    }
}

/// <summary>
/// A late fee waived by staff, with the reason (docs/02-data-model.md, "Late fee waivers", Q-34, Q-151). Never deleted: undoing it
/// marks it reversed and puts the fee back on the loan.
/// </summary>
public class LoanLateFeeWaiver : AuditableEntity
{
    public int LoanLateFeeWaiverId { get; set; }
    public int LoanLateFeeId { get; set; }
    public LoanLateFee LateFee { get; set; } = null!;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public DateOnly WaivedDate { get; set; }
    public bool IsReversed { get; set; }
    public DateOnly? ReversedDate { get; set; }
    public string? ReversalReason { get; set; }
}
