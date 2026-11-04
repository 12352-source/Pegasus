namespace Sls.Domain.Tests;

/// <summary>The payment schedule and payoff check (docs/02-data-model.md, "Payment schedule and payoff check", Q-88).</summary>
public class RepaymentScheduleTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    // The example from the business: $50 from 2026-01-01 for 120, then $51 from 2026-11-15 for 110.
    private static RepaymentSchedule Example() => RepaymentSchedule.Build(
    [
        new TermStep(1, 1, 50m, 120, D(2026, 1, 1)),
        new TermStep(2, 2, 51m, 110, D(2026, 11, 15)),
    ]);

    [Fact]
    public void A_later_term_stops_the_earlier_one_the_month_before_and_can_move_the_due_day()
    {
        var schedule = Example();

        Assert.Equal(10, schedule.Payments.Count(p => p.TermId == 1)); // Jan–Oct on the 1st
        Assert.Equal(D(2026, 10, 1), schedule.Payments.Last(p => p.TermId == 1).DueDate);
        Assert.Equal(120, schedule.Payments.Count);
        Assert.Equal(D(2026, 11, 15), schedule.NextDueAfter(D(2026, 10, 1)));
        Assert.Equal((51m, (int?)2), (schedule.AmountDue(D(2026, 11, 15)), schedule.TermFor(D(2026, 11, 15))));
        Assert.Equal(D(2035, 12, 15), schedule.Payments[^1].DueDate); // 110 payments from 2026-11-15
        Assert.Equal(D(2036, 1, 15), schedule.NextDueAfter(D(2035, 12, 15))); // after the end: monthly on the same day
        Assert.Empty(schedule.GapProblems());
    }

    [Fact]
    public void A_newer_term_replaces_older_ones_starting_in_its_month_or_later()
    {
        var schedule = RepaymentSchedule.Build(
        [
            new TermStep(1, 1, 50m, 12, D(2026, 1, 1)),
            new TermStep(2, 2, 60m, 12, D(2026, 6, 20)),
            new TermStep(3, 3, 70m, 12, D(2026, 6, 5)),  // entered last, starts in June: replaces term 2
        ]);

        Assert.Equal([2], schedule.Replaced);
        Assert.Equal([1, 3], schedule.Steps.Select(s => s.TermId));
        Assert.Equal(D(2026, 5, 1), schedule.Payments.Last(p => p.TermId == 1).DueDate);
    }

    [Fact]
    public void More_than_two_months_between_steps_is_a_problem()
    {
        var schedule = RepaymentSchedule.Build(
        [
            new TermStep(1, 1, 50m, 3, D(2026, 1, 1)),   // Jan, Feb, Mar
            new TermStep(2, 2, 50m, 12, D(2026, 6, 2)),  // more than 2 months after Mar 1
        ]);
        Assert.Contains("more than 2 months", Assert.Single(schedule.GapProblems()));

        var twoMonths = RepaymentSchedule.Build([new TermStep(1, 1, 50m, 3, D(2026, 1, 1)), new TermStep(2, 2, 50m, 12, D(2026, 5, 1))]);
        Assert.Empty(twoMonths.GapProblems());
    }

    [Fact]
    public void The_due_date_follows_the_schedule_onto_the_new_day()
    {
        var schedule = Example();

        var one = DueDateRules.Advance(D(2026, 10, 1), 0m, 50m, schedule, 90m);
        Assert.Equal((D(2026, 11, 15), 0m, 1), (one.NextDueDate, one.PartialAfter, one.MonthsAdvanced));

        // $101 pays October's $50 and November's $51.
        var two = DueDateRules.Advance(D(2026, 10, 1), 0m, 101m, schedule, 90m);
        Assert.Equal((D(2026, 12, 15), 0m, 2), (two.NextDueDate, two.PartialAfter, two.MonthsAdvanced));
    }

    private static List<ScheduledPayment> Monthly(decimal amount, int count, DateOnly first) =>
        [.. Enumerable.Range(0, count).Select(k => new ScheduledPayment(first.AddMonths(k), amount, 0))];

    [Fact]
    public void At_zero_percent_the_payments_must_add_up_to_the_balance()
    {
        var start = new PayoffCalculator.Start(D(2026, 1, 1), D(2026, 1, 1), 1200m, 0m, 0m);

        var exact = PayoffCalculator.Run(start, 0m, Monthly(100m, 12, D(2026, 2, 1)));
        Assert.True(exact.PaysOff && !exact.PaysOffEarly);
        Assert.Equal((12, 1200m), (exact.Used, exact.TotalOfPayments));

        var short_ = PayoffCalculator.Run(start, 0m, Monthly(100m, 11, D(2026, 2, 1)));
        Assert.Equal((false, 100m), (short_.PaysOff, short_.StillOwed));

        var early = PayoffCalculator.Run(start, 0m, Monthly(100m, 13, D(2026, 2, 1)));
        Assert.True(early.PaysOffEarly);

        // The lowest payment, to the cent; the last payment is smaller.
        var odd = start with { Principal = 1201m };
        Assert.Equal(100.09m, PayoffCalculator.PaymentNeeded(odd, 0m, Monthly(100m, 12, D(2026, 2, 1)), 0));
        Assert.Equal(13, PayoffCalculator.PaymentsNeeded(odd, 0m, Monthly(100m, 12, D(2026, 2, 1)), 120));
    }

    [Fact]
    public void Each_payment_pays_interest_through_the_day_before_its_due_date_then_late_fees_then_principal()
    {
        // $10,000 at 3.65% in 2026 is $1.00 a day; July has 31 days.
        var start = new PayoffCalculator.Start(D(2026, 7, 1), D(2026, 7, 1), 10_000m, 0m, 25m);
        var payments = Monthly(100m, 1, D(2026, 8, 1));

        var outcome = PayoffCalculator.Run(start, 3.65m, payments);
        // $31 interest, $25 late fees, $44 principal: 9,956 still owed.
        Assert.Equal(9_956m, outcome.StillOwed);

        var needed = PayoffCalculator.PaymentNeeded(start, 3.65m, Monthly(100m, 120, D(2026, 8, 1)), 0)!.Value;
        Assert.True(PayoffCalculator.Run(start, 3.65m, Monthly(needed, 120, D(2026, 8, 1))).PaysOff);
        Assert.False(PayoffCalculator.Run(start, 3.65m, Monthly(needed - 0.01m, 120, D(2026, 8, 1))).PaysOff);
    }

    [Fact]
    public void Payments_already_due_are_assumed_made_today()
    {
        var start = new PayoffCalculator.Start(D(2026, 7, 1), Today: D(2026, 9, 10), 1_000m, 0m, 0m);
        var outcome = PayoffCalculator.Run(start, 0m, Monthly(100m, 10, D(2026, 8, 1)));
        Assert.Equal([D(2026, 9, 10), D(2026, 9, 10), D(2026, 10, 1)], outcome.Payments.Take(3).Select(p => p.Date));
    }

    [Fact]
    public void The_apr_of_a_level_loan_is_its_rate()
    {
        // $1,000 at 12% a year (1% a month) over 12 months is $88.85 a month.
        var payments = Enumerable.Range(1, 12).Select(k => new PayoffCalculator.Made(D(2026, 1, 1).AddMonths(k), 88.85m)).ToList();
        var apr = AprCalculator.Calculate(D(2026, 1, 1), 1_000m, payments);
        Assert.InRange(apr, 11.98m, 12.02m);

        Assert.Equal(0m, AprCalculator.Calculate(D(2026, 1, 1), 1_200m, [.. Enumerable.Range(1, 12).Select(k => new PayoffCalculator.Made(D(2026, 1, 1).AddMonths(k), 100m))]));
    }
}
