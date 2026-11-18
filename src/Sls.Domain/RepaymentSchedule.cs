namespace Sls.Domain;

/// <summary>A payment term as the schedule sees it. <paramref name="Order"/> is entry order: a later term replaces earlier ones.</summary>
public readonly record struct TermStep(long Order, int TermId, decimal Payment, int Count, DateOnly FirstDue);

public readonly record struct ScheduledPayment(DateOnly DueDate, decimal Amount, int TermId);

/// <summary>Where the due date rules get each month's scheduled payment and the due date after it.</summary>
public interface IDueSchedule
{
    decimal AmountDue(DateOnly dueDate);
    DateOnly NextDueAfter(DateOnly dueDate);
}

/// <summary>
/// A loan's terms as one monthly schedule (docs/02-data-model.md, "Payment schedule and payoff check", Q-88).
/// Each term pays monthly from its first due date, for its number of payments or until the month before the next
/// term starts. A term entered later replaces earlier-entered terms that start in its month or later.
/// </summary>
public sealed class RepaymentSchedule : IDueSchedule
{
    public const int MaxMonthsBetweenPayments = 2;

    /// <summary>The terms in use, by first due date.</summary>
    public IReadOnlyList<TermStep> Steps { get; }
    /// <summary>Terms a later one replaced.</summary>
    public IReadOnlySet<int> Replaced { get; }
    public IReadOnlyList<ScheduledPayment> Payments { get; }

    private RepaymentSchedule(List<TermStep> steps, HashSet<int> replaced, List<ScheduledPayment> payments)
    {
        Steps = steps;
        Replaced = replaced;
        Payments = payments;
    }

    public static RepaymentSchedule Build(IEnumerable<TermStep> terms)
    {
        var kept = new List<TermStep>();
        var replaced = new HashSet<int>();
        foreach (var term in terms.OrderBy(t => t.Order))
        {
            var monthStart = MonthStart(term.FirstDue);
            foreach (var older in kept.Where(k => k.FirstDue >= monthStart).ToList())
            {
                kept.Remove(older);
                replaced.Add(older.TermId);
            }
            kept.Add(term);
        }
        kept.Sort((a, b) => a.FirstDue.CompareTo(b.FirstDue));

        var payments = new List<ScheduledPayment>();
        for (var i = 0; i < kept.Count; i++)
        {
            var step = kept[i];
            DateOnly? stopAt = i + 1 < kept.Count ? MonthStart(kept[i + 1].FirstDue) : null;
            for (var k = 0; k < step.Count; k++)
            {
                var due = step.FirstDue.AddMonths(k);
                if (due >= stopAt) break;
                payments.Add(new ScheduledPayment(due, step.Payment, step.TermId));
            }
        }
        return new RepaymentSchedule(kept, replaced, payments);
    }

    private static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>Steps more than <see cref="MaxMonthsBetweenPayments"/> months apart. A gap that holds a deferment (no payment is due then) is not a problem.</summary>
    public List<string> GapProblems(IReadOnlyList<(DateOnly Start, DateOnly End)>? deferments = null)
    {
        var problems = new List<string>();
        for (var i = 1; i < Steps.Count; i++)
        {
            var previous = Steps[i - 1];
            var last = Payments.Last(p => p.TermId == previous.TermId).DueDate;
            if (Steps[i].FirstDue > last.AddMonths(MaxMonthsBetweenPayments)
                && !(deferments ?? []).Any(d => d.Start >= previous.FirstDue && d.End < Steps[i].FirstDue))
                problems.Add($"The term starting {previous.FirstDue:yyyy-MM-dd} ends with a payment on {last:yyyy-MM-dd}, more than "
                    + $"{MaxMonthsBetweenPayments} months before the next term starts on {Steps[i].FirstDue:yyyy-MM-dd}. "
                    + "Give it more payments, or start the next term sooner.");
        }
        return problems;
    }

    /// <summary>The term a due date falls in: its scheduled payment's, else the latest step started by then, else the first.</summary>
    public int? TermFor(DateOnly dueDate)
    {
        foreach (var p in Payments)
            if (p.DueDate == dueDate) return p.TermId;
        var started = Steps.LastOrDefault(s => s.FirstDue <= dueDate);
        return started != default ? started.TermId : Steps.Count > 0 ? Steps[0].TermId : null;
    }

    public decimal AmountDue(DateOnly dueDate)
    {
        var termId = TermFor(dueDate);
        return Steps.FirstOrDefault(s => s.TermId == termId).Payment;
    }

    /// <summary>The schedule's next due date; after its last payment, a month later on the same day.</summary>
    public DateOnly NextDueAfter(DateOnly dueDate)
    {
        foreach (var p in Payments)
            if (p.DueDate > dueDate) return p.DueDate;
        return dueDate.AddMonths(1);
    }

    /// <summary>The payments still to come for a loan whose next due date is <paramref name="nextDue"/>.</summary>
    public List<ScheduledPayment> From(DateOnly nextDue) => Payments.Where(p => p.DueDate >= nextDue).ToList();
}

/// <summary>
/// Plays a schedule forward to see whether it pays the loan off (Q-88): each payment made on its due date (or
/// <see cref="Start.Today"/> if that's passed), interest charged day by day up to the day before, then the payment
/// applied late fees → interest → principal. No new late fees; the rate stays as it is. The last payment may be
/// smaller than scheduled.
/// </summary>
public static class PayoffCalculator
{
    /// <param name="FirstInterestDay">The first day not yet charged.</param>
    /// <param name="Today">Payments due before this are assumed made on it.</param>
    public readonly record struct Start(DateOnly FirstInterestDay, DateOnly Today, decimal Principal, decimal InterestAccrued, decimal LateFees)
    {
        public decimal Owed => PaymentSplit.Payoff(InterestAccrued, LateFees, Principal);
    }

    public readonly record struct Made(DateOnly Date, decimal Amount);

    public sealed record Outcome(bool PaysOff, int Scheduled, decimal StillOwed, IReadOnlyList<Made> Payments)
    {
        public int Used => Payments.Count;
        public decimal TotalOfPayments => Payments.Sum(p => p.Amount);
        public Made? Final => Payments.Count > 0 ? Payments[^1] : null;
        public bool PaysOffEarly => PaysOff && Used < Scheduled;
    }

    public static Outcome Run(Start start, decimal annualRatePercent, IReadOnlyList<ScheduledPayment> payments)
    {
        var (principal, interest, fees) = (start.Principal, start.InterestAccrued, start.LateFees);
        var day = start.FirstInterestDay;
        var made = new List<Made>();

        foreach (var scheduled in payments)
        {
            if (PaymentSplit.Payoff(interest, fees, principal) <= 0) break;
            var payDay = scheduled.DueDate < start.Today ? start.Today : scheduled.DueDate;
            for (; day < payDay; day = day.AddDays(1))
                if (principal > 0) interest += InterestMath.DailyInterest(principal, annualRatePercent, day);

            var amount = Math.Min(scheduled.Amount, PaymentSplit.Payoff(interest, fees, principal));
            var split = PaymentSplit.Apply(amount, interest, fees, principal);
            interest -= split.Interest;
            fees -= split.LateFee;
            principal -= split.Principal;
            made.Add(new Made(payDay, amount));
        }
        var owed = PaymentSplit.Payoff(interest, fees, principal);
        return new Outcome(owed <= 0, payments.Count, Math.Max(0m, owed), made);
    }

    /// <summary>
    /// The lowest payment, to the cent, for <paramref name="termId"/>'s payments (the others kept) that pays the loan
    /// off. Null if even paying everything owed at once each time wouldn't (no payments for that term).
    /// </summary>
    public static decimal? PaymentNeeded(Start start, decimal annualRatePercent, IReadOnlyList<ScheduledPayment> payments, int termId)
    {
        if (!payments.Any(p => p.TermId == termId)) return null;
        bool PaysOffAt(decimal amount) =>
            Run(start, annualRatePercent, payments.Select(p => p.TermId == termId ? p with { Amount = amount } : p).ToList()).PaysOff;

        // Paying the whole balance plus all the interest it could ever build up is always enough.
        var years = Math.Max(1m, (payments[^1].DueDate.DayNumber - start.FirstInterestDay.DayNumber) / 365m + 1m);
        var high = InterestMath.ToCents(start.Owed * (1m + annualRatePercent / 100m * years)) + 0.01m;
        if (!PaysOffAt(high)) return null;
        var low = 0m; // never enough
        while (high - low > 0.01m)
        {
            var middle = Math.Floor((low + high) / 2m * 100m) / 100m;
            if (middle <= low) middle = low + 0.01m;
            if (PaysOffAt(middle)) high = middle; else low = middle;
        }
        return high;
    }

    /// <summary>
    /// How many payments it takes if the last one's amount carries on monthly after the schedule ends, up to
    /// <paramref name="maxPayments"/>. Null if it still doesn't pay off then (the payment barely covers the interest).
    /// </summary>
    public static int? PaymentsNeeded(Start start, decimal annualRatePercent, IReadOnlyList<ScheduledPayment> payments, int maxPayments)
    {
        if (payments.Count == 0) return null;
        var extended = payments.ToList();
        var last = payments[^1];
        for (var k = 1; extended.Count < maxPayments; k++)
            extended.Add(last with { DueDate = last.DueDate.AddMonths(k) });
        var outcome = Run(start, annualRatePercent, extended);
        return outcome.PaysOff ? outcome.Used : null;
    }
}

/// <summary>
/// The annual percentage rate of a payment schedule by the U.S. actuarial method (Regulation Z, Appendix J), with a
/// monthly unit period: the rate at which the payments, discounted back to the advance date, add up to the amount
/// financed. Odd days are a fraction of a 30-day month. To confirm with Compliance (Q-90).
/// </summary>
public static class AprCalculator
{
    /// <returns>Percent (5.125 = 5.125%), to 6 decimals.</returns>
    public static decimal Calculate(DateOnly advanceDate, decimal amountFinanced, IReadOnlyList<PayoffCalculator.Made> payments)
    {
        if (amountFinanced <= 0 || payments.Count == 0 || payments.Sum(p => p.Amount) <= amountFinanced) return 0m;

        // Each payment's distance from the advance date: whole months counted back from the payment, then odd days.
        var periods = payments.Select(p =>
        {
            var months = 0;
            while (p.Date.AddMonths(-(months + 1)) >= advanceDate) months++;
            var odd = (p.Date.AddMonths(-months).DayNumber - advanceDate.DayNumber) / 30m;
            return (p.Amount, Months: months, Fraction: odd);
        }).ToList();

        // Discounting by powers of 1 ÷ (1 + rate) keeps every number at most 1, so nothing overflows.
        decimal PresentValue(decimal monthlyRate)
        {
            var discount = 1m / (1m + monthlyRate);
            return periods.Sum(x => x.Amount * Power(discount, x.Months) / (1m + x.Fraction * monthlyRate));
        }

        // The present value falls as the rate rises: halve the range until it's narrower than the rounding.
        decimal low = 0m, high = 0.1m;
        for (var i = 0; i < 20 && PresentValue(high) > amountFinanced; i++) high *= 2m;
        for (var i = 0; i < 80 && high - low > 0.000_000_000_1m; i++)
        {
            var middle = (low + high) / 2m;
            if (PresentValue(middle) > amountFinanced) low = middle; else high = middle;
        }
        return Math.Round((low + high) / 2m * 12m * 100m, 6, MidpointRounding.AwayFromZero);
    }

    private static decimal Power(decimal value, int exponent)
    {
        var result = 1m;
        while (exponent > 0)
        {
            if ((exponent & 1) == 1) result *= value;
            value *= value;
            exponent >>= 1;
        }
        return result;
    }
}
