namespace Sls.Domain.Tests;

/// <summary>Days and amount past due, and the late fee for one missed installment (docs/02-data-model.md, Q-86, Q-111, Q-113, Q-126).</summary>
public class DelinquencyRulesTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    // $100 a month from 2026-04-01.
    private static RepaymentSchedule Schedule() => RepaymentSchedule.Build([new TermStep(1, 1, 100m, 120, D(2026, 4, 1))]);

    [Fact]
    public void Past_due_counts_every_due_date_that_has_passed_less_the_partial_payment()
    {
        var pastDue = DelinquencyRules.Compute(Schedule(), D(2026, 4, 1), partial: 10m, asOf: D(2026, 6, 15));

        Assert.Equal(75, pastDue.Days); // from the next due date, April 1
        Assert.Equal([D(2026, 4, 1), D(2026, 5, 1), D(2026, 6, 1)], pastDue.Missed.Select(m => m.DueDate));
        Assert.Equal(290m, pastDue.Amount); // 3 × $100 − $10
    }

    [Fact]
    public void Nothing_is_past_due_on_or_before_the_due_date()
    {
        var onTheDay = DelinquencyRules.Compute(Schedule(), D(2026, 4, 1), 0m, D(2026, 4, 1));
        Assert.Equal((0, 0m), (onTheDay.Days, onTheDay.Amount));
        Assert.Empty(onTheDay.Missed);
        Assert.Equal(0, DelinquencyRules.Compute(Schedule(), D(2026, 7, 1), 0m, D(2026, 6, 15)).Days); // paid ahead
        Assert.Equal(1, DelinquencyRules.Compute(Schedule(), D(2026, 4, 1), 0m, D(2026, 4, 2)).Days);
    }

    [Fact]
    public void A_loan_is_delinquent_only_above_the_programs_minimum_past_due_amount()
    {
        var pastDue = DelinquencyRules.Compute(Schedule(), D(2026, 4, 1), 90m, D(2026, 4, 10)); // $10 past due
        Assert.True(DelinquencyRules.IsDelinquent(pastDue, 0m));
        Assert.True(DelinquencyRules.IsDelinquent(pastDue, 9.99m));
        Assert.False(DelinquencyRules.IsDelinquent(pastDue, 10m)); // at the minimum: not delinquent
        Assert.False(DelinquencyRules.IsDelinquent(DelinquencyRules.Compute(Schedule(), D(2026, 4, 1), 0m, D(2026, 4, 1)), 0m));
    }

    [Fact]
    public void The_first_delinquency_date_is_set_at_30_days_kept_and_cleared_when_caught_up()
    {
        var today = D(2026, 5, 10);
        Assert.Null(DelinquencyRules.FirstDelinquency(null, true, 29, 10, today));              // not yet 30
        Assert.Equal(today, DelinquencyRules.FirstDelinquency(null, true, 30, 10, today));      // the night it's first seen
        Assert.Equal(D(2026, 5, 1), DelinquencyRules.FirstDelinquency(D(2026, 5, 1), true, 45, 10, today)); // kept
        Assert.Equal(D(2026, 5, 1), DelinquencyRules.FirstDelinquency(D(2026, 5, 1), true, 12, 10, today)); // a partial catch-up isn't clearing
        Assert.Null(DelinquencyRules.FirstDelinquency(D(2026, 5, 1), true, 5, 10, today));      // below the first step
        Assert.Null(DelinquencyRules.FirstDelinquency(D(2026, 5, 1), false, 0, 10, today));     // nothing past due
    }

    [Fact]
    public void A_percent_fee_uses_the_installment_less_the_partial_only_for_the_oldest_installment()
    {
        // The business's example: $100 due, a $10 partial, a 5% fee.
        var april = LateFeeRules.Compute(LateFeeTypes.Percent, 5m, null, null, null, 0m, scheduled: 100m, partialDeducted: 10m);
        Assert.Equal((90m, 4.50m), (april.Base, april.Charged));
        var may = LateFeeRules.Compute(LateFeeTypes.Percent, 5m, null, null, null, 4.50m, scheduled: 100m, partialDeducted: 0m);
        Assert.Equal((100m, 5.00m), (may.Base, may.Charged)); // the full payment, not $200 and not $190
    }

    [Fact]
    public void A_fixed_fee_ignores_the_base_and_the_limits_apply_in_order()
    {
        Assert.Equal(15m, LateFeeRules.Compute(LateFeeTypes.Fixed, 15m, null, null, null, 0m, 100m, 90m).Charged);
        Assert.Equal(5m, LateFeeRules.Compute(LateFeeTypes.Percent, 2m, 5m, 25m, null, 0m, 100m, 0m).Charged);   // 2% = $2 → the $5 minimum
        Assert.Equal(25m, LateFeeRules.Compute(LateFeeTypes.Percent, 50m, 5m, 25m, null, 0m, 100m, 0m).Charged); // 50% = $50 → the $25 maximum
        Assert.Equal(0.13m, LateFeeRules.Compute(LateFeeTypes.Percent, 12.5m, null, null, null, 0m, 1m, 0m).Charged); // $0.125 → nearest cent (Q-45)
        Assert.Equal(0m, LateFeeRules.Compute(LateFeeTypes.None, 0m, null, null, null, 0m, 100m, 0m).Charged);
    }

    [Fact]
    public void The_lifetime_cap_cuts_the_fee_to_what_is_left_and_then_to_nothing()
    {
        // A $100 cap with $99 already counted: the next fee is cut to $1, then nothing (Q-113a).
        var cut = LateFeeRules.Compute(LateFeeTypes.Fixed, 15m, null, null, 100m, 99m, 100m, 0m);
        Assert.Equal((15m, 1m), (cut.BeforeLimits, cut.Charged));
        Assert.Equal(0m, LateFeeRules.Compute(LateFeeTypes.Fixed, 15m, null, null, 100m, 100m, 100m, 0m).Charged);
        Assert.Equal(0m, LateFeeRules.Compute(LateFeeTypes.Fixed, 15m, null, null, 100m, 130m, 100m, 0m).Charged);
    }
}
