using Sls.Domain;

namespace Sls.Domain.Tests;

public class PaymentMathTests
{
    [Fact]
    public void Daily_interest_uses_365_or_366_days()
    {
        // $10,000 at 3.65%: exactly $1.00 a day in a 365-day year.
        Assert.Equal(1.00m, InterestMath.DailyInterest(10_000m, 3.65m, new DateOnly(2026, 3, 1)));
        // The same loan in a leap year: 365 / 366 = 0.997268 dollars a day, so $1.00.
        Assert.Equal(1.00m, InterestMath.DailyInterest(10_000m, 3.65m, new DateOnly(2028, 3, 1)));
        Assert.Equal(0.99m, InterestMath.DailyInterest(9_900m, 3.65m, new DateOnly(2028, 3, 1))); // 0.987295
        // 31 Dec 2027 (365-day year) and 1 Jan 2028 (366) straddle the boundary.
        Assert.Equal(365, InterestMath.DaysInYear(new DateOnly(2027, 12, 31)));
        Assert.Equal(366, InterestMath.DaysInYear(new DateOnly(2028, 1, 1)));
    }

    [Fact]
    public void Daily_interest_is_rounded_to_the_cent_half_up()
    {
        // Q-29: 12,500 × 5.125% ÷ 365 = 1.755136986… → 1.76
        Assert.Equal(1.76m, InterestMath.DailyInterest(12_500m, 5.125m, new DateOnly(2026, 11, 1)));
        // 1,000 × 5% ÷ 365 = 0.136986… → 0.14
        Assert.Equal(0.14m, InterestMath.DailyInterest(1_000m, 5m, new DateOnly(2026, 11, 1)));
        // Exactly half a cent rounds up: 4,562.50 × 1% ÷ 365 = 0.125 → 0.13; just under half rounds down.
        Assert.Equal(0.13m, InterestMath.DailyInterest(4_562.50m, 1m, new DateOnly(2026, 11, 1)));
        Assert.Equal(0.12m, InterestMath.DailyInterest(4_562.49m, 1m, new DateOnly(2026, 11, 1)));
        // Under half a cent a day is no interest at all: 3.00 × 5% ÷ 365 = 0.000411.
        Assert.Equal(0m, InterestMath.DailyInterest(3m, 5m, new DateOnly(2026, 11, 1)));
    }

    [Theory]
    [InlineData("12.345", "12.35")] // half up (Q-62)
    [InlineData("12.344999", "12.34")]
    [InlineData("12.335", "12.34")]
    public void Cents_round_half_up(string value, string expected) =>
        Assert.Equal(decimal.Parse(expected), InterestMath.ToCents(decimal.Parse(value)));

    [Fact]
    public void A_payment_pays_late_fees_then_interest_then_principal()
    {
        // Q-09 (changed 2026-11-10): fees $15, interest $12.35, principal $1,000.
        Assert.Equal(new PaymentSplit(12.35m, 15m, 72.65m), PaymentSplit.Apply(100m, 12.345m, 15m, 1000m));
        Assert.Equal(new PaymentSplit(0m, 10m, 0m), PaymentSplit.Apply(10m, 12.345m, 15m, 1000m));     // not even all the fee
        Assert.Equal(new PaymentSplit(5m, 15m, 0m), PaymentSplit.Apply(20m, 12.345m, 15m, 1000m));     // all the fee, part of the interest
        Assert.Equal(new PaymentSplit(12.35m, 15m, 0m), PaymentSplit.Apply(27.35m, 12.345m, 15m, 1000m)); // fee and interest exactly, no principal
        Assert.Equal(new PaymentSplit(12.35m, 0m, 87.65m), PaymentSplit.Apply(100m, 12.345m, 0m, 1000m)); // no fee: interest then principal
    }

    [Fact]
    public void Returned_payment_and_skip_tracing_fees_are_paid_after_late_fees_and_before_interest()
    {
        // Q-138: late fees $15, returned $20, skip tracing $30, interest $12.35, principal $1,000.
        var full = PaymentSplit.Apply(100m, 12.345m, 15m, 1000m, ApplicationMethods.Standard, 20m, 30m);
        Assert.Equal((12.35m, 15m, 22.65m, 20m, 30m), (full.Interest, full.LateFee, full.Principal, full.ReturnedFee, full.SkipTraceFee));
        var partial = PaymentSplit.Apply(40m, 12.345m, 15m, 1000m, ApplicationMethods.Standard, 20m, 30m); // late fee, returned fee, part of the skip tracing fee
        Assert.Equal((0m, 15m, 0m, 20m, 5m), (partial.Interest, partial.LateFee, partial.Principal, partial.ReturnedFee, partial.SkipTraceFee));
        var noFees = PaymentSplit.Apply(100m, 12.345m, 15m, 1000m); // balances not given: as before
        Assert.Equal((0m, 0m), (noFees.ReturnedFee, noFees.SkipTraceFee));
        Assert.Equal(1077.35m, PaymentSplit.Payoff(12.345m, 15m, 1000m, 20m, 30m));
        Assert.Throws<PaymentTooLargeException>(() => PaymentSplit.Apply(1077.36m, 12.345m, 15m, 1000m, ApplicationMethods.Standard, 20m, 30m));
        // A late-fee-only payment never touches the other fee balances.
        Assert.Equal(new PaymentSplit(0m, 10m, 0m), PaymentSplit.Apply(10m, 12.345m, 15m, 1000m, ApplicationMethods.LateFeeOnly, 20m, 30m));
    }

    [Fact]
    public void A_payment_can_be_the_payoff_but_not_more()
    {
        Assert.Equal(1027.35m, PaymentSplit.Payoff(12.345m, 15m, 1000m));
        Assert.Equal(new PaymentSplit(12.35m, 15m, 1000m), PaymentSplit.Apply(1027.35m, 12.345m, 15m, 1000m));
        var ex = Assert.Throws<PaymentTooLargeException>(() => PaymentSplit.Apply(1027.36m, 12.345m, 15m, 1000m));
        Assert.Equal(1027.35m, ex.Payoff);
    }

    [Fact]
    public void A_single_balance_payment_goes_only_there_and_cant_be_more_than_it()
    {
        // Q-91: interest owed is $12.35 (rounded), fees $15, principal $1,000.
        Assert.Equal(new PaymentSplit(0m, 0m, 1000m), PaymentSplit.Apply(1000m, 12.345m, 15m, 1000m, ApplicationMethods.PrincipalOnly));
        Assert.Equal(new PaymentSplit(12.35m, 0m, 0m), PaymentSplit.Apply(12.35m, 12.345m, 15m, 1000m, ApplicationMethods.InterestOnly));
        Assert.Equal(new PaymentSplit(0m, 10m, 0m), PaymentSplit.Apply(10m, 12.345m, 15m, 1000m, ApplicationMethods.LateFeeOnly));

        var tooMuchInterest = Assert.Throws<PaymentTooLargeException>(() => PaymentSplit.Apply(12.36m, 12.345m, 15m, 1000m, ApplicationMethods.InterestOnly));
        Assert.Equal((12.35m, "interest"), (tooMuchInterest.Payoff, tooMuchInterest.Balance));
        Assert.Throws<PaymentTooLargeException>(() => PaymentSplit.Apply(15.01m, 12.345m, 15m, 1000m, ApplicationMethods.LateFeeOnly));
        Assert.Throws<PaymentTooLargeException>(() => PaymentSplit.Apply(1000.01m, 12.345m, 15m, 1000m, ApplicationMethods.PrincipalOnly));
    }

    /// <summary>The worked example in docs/02-data-model.md: scheduled $100, on-time 90%, so the threshold is $90.</summary>
    [Theory]
    [InlineData("2026-03-01", "0", "150", "2026-04-01", "50", 1)]
    [InlineData("2026-04-01", "50", "45", "2026-05-01", "0", 1)]
    [InlineData("2026-05-01", "0", "50", "2026-05-01", "50", 0)]
    [InlineData("2026-05-01", "50", "50", "2026-06-01", "0", 1)]
    [InlineData("2026-06-01", "0", "190", "2026-08-01", "0", 2)]
    [InlineData("2026-08-01", "0", "300", "2026-11-01", "0", 3)]
    public void Due_dates_follow_the_worked_example(string due, string partial, string payment, string newDue, string newPartial, int months)
    {
        var result = DueDateRules.Advance(DateOnly.Parse(due), decimal.Parse(partial), decimal.Parse(payment), 100m, 90m);
        Assert.Equal((DateOnly.Parse(newDue), decimal.Parse(newPartial), months), (result.NextDueDate, result.PartialAfter, result.MonthsAdvanced));
    }
}
