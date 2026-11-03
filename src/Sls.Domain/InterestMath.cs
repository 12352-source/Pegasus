namespace Sls.Domain;

/// <summary>
/// Simple daily interest, actual/actual (CLAUDE.md, Q-08): each day's interest is
/// principal × annual rate ÷ days in that day's year (365, or 366 in a leap year), kept to 6 decimals.
/// </summary>
public static class InterestMath
{
    public static int DaysInYear(DateOnly day) => DateTime.IsLeapYear(day.Year) ? 366 : 365;

    /// <param name="annualRatePercent">5.125 = 5.125%.</param>
    public static decimal DailyInterest(decimal principal, decimal annualRatePercent, DateOnly day) =>
        Math.Round(principal * annualRatePercent / 100m / DaysInYear(day), 6, MidpointRounding.AwayFromZero);

    /// <summary>To cents, half up ($12.345 → $12.35, Q-62). Used when a payment is applied.</summary>
    public static decimal ToCents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>How one payment divides between interest, late fees and principal (Q-09: in that order).</summary>
public readonly record struct PaymentSplit(decimal Interest, decimal LateFee, decimal Principal)
{
    /// <summary>
    /// Interest owed is the accrued interest rounded to cents; the payment covers that first, then the
    /// late fee balance, then principal. Throws if the payment is more than the payoff amount (Q-63).
    /// </summary>
    public static PaymentSplit Apply(decimal amount, decimal interestAccrued, decimal lateFeeBalance, decimal principal)
    {
        var interestDue = Math.Max(0m, InterestMath.ToCents(interestAccrued));
        var fees = Math.Max(0m, lateFeeBalance);
        var payoff = interestDue + fees + principal;
        if (amount > payoff) throw new PaymentTooLargeException(payoff);

        var interest = Math.Min(amount, interestDue);
        var fee = Math.Min(amount - interest, fees);
        return new PaymentSplit(interest, fee, amount - interest - fee);
    }

    public static decimal Payoff(decimal interestAccrued, decimal lateFeeBalance, decimal principal) =>
        Math.Max(0m, InterestMath.ToCents(interestAccrued)) + Math.Max(0m, lateFeeBalance) + principal;
}

public sealed class PaymentTooLargeException(decimal payoff)
    : Exception($"The payment is more than the {payoff:C} the borrower owes on that date.")
{
    public decimal Payoff { get; } = payoff;
}

/// <summary>The due date rules (docs/02-data-model.md, "Due date rules"): how far one payment moves NextPaymentDueDate.</summary>
public static class DueDateRules
{
    public readonly record struct Result(DateOnly NextDueDate, decimal PartialAfter, int MonthsAdvanced);

    /// <param name="paymentAmount">The whole payment, including any part that went to late fees (Q-51).</param>
    /// <param name="onTimePercent">The program's on-time percent (90 = 90%).</param>
    public static Result Advance(DateOnly nextDueDate, decimal partialBefore, decimal paymentAmount,
        decimal scheduledPayment, decimal onTimePercent)
    {
        if (scheduledPayment <= 0) return new Result(nextDueDate, partialBefore, 0);

        var threshold = scheduledPayment * onTimePercent / 100m;
        var available = paymentAmount + partialBefore;
        var months = (int)Math.Floor(available / scheduledPayment);
        var leftover = available - months * scheduledPayment;

        if (leftover >= threshold)
        {
            months++;
            leftover = 0;
        }
        return new Result(nextDueDate.AddMonths(months), InterestMath.ToCents(leftover), months);
    }
}
