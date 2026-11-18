namespace Sls.Domain;

/// <summary>
/// Picks the repayment terms the nightly batch makes when a deferment ends (docs/02-data-model.md, "Deferments", Q-131): the program's
/// maximum number of payments (less any already scheduled), with the lowest payment that pays the loan off in them. If that payment is
/// under the program's minimum, it tries fewer payments until the payment reaches the minimum.
/// </summary>
public static class RepaymentTermSearch
{
    /// <summary>The most tries before the search gives up (users, 2026-11-18).</summary>
    public const int MaxTries = 500;

    /// <param name="Payment">The monthly payment, to the cent.</param>
    /// <param name="Count">The number of payments.</param>
    /// <param name="Found">True when the terms are a real answer: a payment of at least the minimum that pays the loan off in <paramref name="Count"/> payments, or the minimum payment when the balance is small enough that it pays off sooner. False: the search ran out of tries or the minimum never pays it off, so staff must review the terms.</param>
    /// <param name="Tries">How many numbers of payments were tried.</param>
    public sealed record Result(decimal Payment, int Count, bool Found, int Tries);

    /// <param name="start">What is owed at the day repayment starts.</param>
    /// <param name="firstDue">The first payment's due date; later ones are monthly.</param>
    /// <param name="maxPayments">The program's maximum, less payments already scheduled.</param>
    public static Result Find(PayoffCalculator.Start start, decimal annualRatePercent, DateOnly firstDue, int maxPayments, decimal minimumPayment, int maxTries = MaxTries)
    {
        if (maxPayments < 1) return new Result(minimumPayment, 1, false, 0);
        var tries = 0;

        // The lowest payment that pays off in exactly this many payments, or null.
        decimal? Needed(int count)
        {
            tries++;
            var schedule = RepaymentSchedule.Build([new TermStep(1, 0, minimumPayment, count, firstDue)]);
            return PayoffCalculator.PaymentNeeded(start, annualRatePercent, schedule.Payments, 0);
        }

        // Fewer payments mean a higher payment, so look for the most payments whose payment is still at least the minimum.
        // A bisection over the count, never more than maxTries tries.
        var best = (Count: 0, Payment: 0m);
        int low = 1, high = maxPayments;
        while (low <= high && tries < maxTries)
        {
            var middle = (low + high) / 2;
            if (Needed(middle) is { } payment && payment >= minimumPayment)
            {
                best = (middle, payment);
                low = middle + 1; // this works; try more payments
            }
            else
                high = middle - 1;
        }
        var searched = low > high; // false: it stopped on the tries limit before it had narrowed down the answer
        if (best.Count > 0 && searched) return new Result(best.Payment, best.Count, true, tries);

        // No count gives a payment of at least the minimum (a small balance): the minimum pays it off sooner, in as many payments as it takes.
        // If the search stopped because it ran out of tries, it is not a real answer: Found is false and staff review it.
        var sched = RepaymentSchedule.Build([new TermStep(1, 0, minimumPayment, maxPayments, firstDue)]);
        var outcome = PayoffCalculator.Run(start, annualRatePercent, sched.Payments);
        return new Result(minimumPayment, outcome.PaysOff ? Math.Max(1, outcome.Used) : maxPayments, outcome.PaysOff && searched, tries);
    }
}
