namespace Sls.Domain;

/// <summary>
/// Simple daily interest, actual/actual (CLAUDE.md, Q-08): each day's interest is
/// principal × annual rate ÷ days in that day's year (365, or 366 in a leap year), rounded to the cent, half up (Q-29).
/// </summary>
public static class InterestMath
{
    public static int DaysInYear(DateOnly day) => DateTime.IsLeapYear(day.Year) ? 366 : 365;

    /// <param name="annualRatePercent">5.125 = 5.125%.</param>
    public static decimal DailyInterest(decimal principal, decimal annualRatePercent, DateOnly day) =>
        ToCents(principal * annualRatePercent / 100m / DaysInYear(day));

    /// <summary>To cents, half up ($12.345 → $12.35, Q-29, Q-62).</summary>
    public static decimal ToCents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// How one payment divides between the fee balances, interest and principal (Q-09 and Q-138: late fees, returned payment fees,
/// skip tracing fees, interest, principal, in that order, as HELMS does for late fees).
/// </summary>
public readonly record struct PaymentSplit(decimal Interest, decimal LateFee, decimal Principal)
{
    /// <summary>The part for the returned payment fee balance (Q-138). 0 unless the loan owes one.</summary>
    public decimal ReturnedFee { get; init; }
    /// <summary>The part for the skip tracing fee balance (Q-138). 0 unless the loan owes one.</summary>
    public decimal SkipTraceFee { get; init; }

    /// <summary>
    /// The payment covers the late fee balance first, then the returned payment and skip tracing fee balances, then the interest owed
    /// (the accrued interest, already in cents, Q-29: past-due and current interest are one balance), then principal. Throws if the payment
    /// is more than the payoff amount (Q-63).
    /// </summary>
    /// <param name="method">One of <see cref="ApplicationMethods"/> (Q-91). A single-balance payment can't be more than that balance.</param>
    public static PaymentSplit Apply(decimal amount, decimal interestAccrued, decimal lateFeeBalance, decimal principal,
        string method = ApplicationMethods.Standard, decimal returnedFeeBalance = 0m, decimal skipTraceFeeBalance = 0m)
    {
        var interestDue = Math.Max(0m, InterestMath.ToCents(interestAccrued));
        var fees = Math.Max(0m, lateFeeBalance);
        switch (method)
        {
            case ApplicationMethods.PrincipalOnly:
                if (amount > principal) throw new PaymentTooLargeException(principal, "principal");
                return new PaymentSplit(0m, 0m, amount);
            case ApplicationMethods.InterestOnly:
                if (amount > interestDue) throw new PaymentTooLargeException(interestDue, "interest");
                return new PaymentSplit(amount, 0m, 0m);
            case ApplicationMethods.LateFeeOnly:
                if (amount > fees) throw new PaymentTooLargeException(fees, "late fees");
                return new PaymentSplit(0m, amount, 0m);
        }

        var returnedDue = Math.Max(0m, returnedFeeBalance);
        var skipDue = Math.Max(0m, skipTraceFeeBalance);
        var payoff = interestDue + fees + returnedDue + skipDue + principal;
        if (amount > payoff) throw new PaymentTooLargeException(payoff);
        var fee = Math.Min(amount, fees);
        var returned = Math.Min(amount - fee, returnedDue);
        var skip = Math.Min(amount - fee - returned, skipDue);
        var interest = Math.Min(amount - fee - returned - skip, interestDue);
        return new PaymentSplit(interest, fee, amount - fee - returned - skip - interest) { ReturnedFee = returned, SkipTraceFee = skip };
    }

    public static decimal Payoff(decimal interestAccrued, decimal lateFeeBalance, decimal principal, decimal returnedFeeBalance = 0m, decimal skipTraceFeeBalance = 0m) =>
        Math.Max(0m, InterestMath.ToCents(interestAccrued)) + Math.Max(0m, lateFeeBalance) + Math.Max(0m, returnedFeeBalance) + Math.Max(0m, skipTraceFeeBalance) + principal;
}

/// <param name="balance">For a single-balance payment (Q-91), which balance it went over; null for the payoff.</param>
public sealed class PaymentTooLargeException(decimal payoff, string? balance = null)
    : Exception(balance is null
        ? $"The payment is more than the {payoff:C} the borrower owes on that date."
        : $"The payment is more than the {payoff:C} of {balance} owed on that date.")
{
    public decimal Payoff { get; } = payoff;
    public string? Balance { get; } = balance;
}

/// <summary>The due date rules (docs/02-data-model.md, "Due date rules"): how far one payment moves NextPaymentDueDate.</summary>
public static class DueDateRules
{
    public readonly record struct Result(DateOnly NextDueDate, decimal PartialAfter, int MonthsAdvanced);

    /// <param name="paymentAmount">The whole payment, including any part that went to late fees (Q-51).</param>
    /// <param name="onTimePercent">The program's on-time percent (90 = 90%).</param>
    public static Result Advance(DateOnly nextDueDate, decimal partialBefore, decimal paymentAmount,
        decimal scheduledPayment, decimal onTimePercent) =>
        Advance(nextDueDate, partialBefore, paymentAmount, new Monthly(scheduledPayment), onTimePercent);

    /// <summary>
    /// The same rules along a schedule whose amount and due day can change from term to term (Q-88): each scheduled
    /// payment the money covers moves the due date to the schedule's next date.
    /// </summary>
    public static Result Advance(DateOnly nextDueDate, decimal partialBefore, decimal paymentAmount,
        IDueSchedule schedule, decimal onTimePercent)
    {
        var due = nextDueDate;
        var scheduled = schedule.AmountDue(due);
        if (scheduled <= 0) return new Result(nextDueDate, partialBefore, 0);

        var leftover = paymentAmount + partialBefore;
        var months = 0;
        while (scheduled > 0 && leftover >= scheduled)
        {
            leftover -= scheduled;
            due = schedule.NextDueAfter(due);
            months++;
            scheduled = schedule.AmountDue(due);
        }

        if (scheduled > 0 && leftover >= scheduled * onTimePercent / 100m)
        {
            due = schedule.NextDueAfter(due);
            months++;
            leftover = 0;
        }
        return new Result(due, InterestMath.ToCents(leftover), months);
    }

    /// <summary>One amount, due on the same day every month.</summary>
    private sealed class Monthly(decimal amount) : IDueSchedule
    {
        public decimal AmountDue(DateOnly dueDate) => amount;
        public DateOnly NextDueAfter(DateOnly dueDate) => dueDate.AddMonths(1);
    }
}
