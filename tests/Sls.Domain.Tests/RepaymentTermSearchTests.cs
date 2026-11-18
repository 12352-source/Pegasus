using Sls.Domain;

namespace Sls.Domain.Tests;

public class RepaymentTermSearchTests
{
    private static readonly DateOnly Start = new(2027, 3, 2);
    private static readonly DateOnly FirstDue = new(2027, 4, 1);

    private static PayoffCalculator.Start Owing(decimal principal) => new(Start, Start, principal, 0m, 0m);

    private static bool PaysOff(PayoffCalculator.Start start, decimal rate, RepaymentTermSearch.Result r)
    {
        var schedule = RepaymentSchedule.Build([new TermStep(1, 0, r.Payment, r.Count, FirstDue)]);
        return PayoffCalculator.Run(start, rate, schedule.Payments).PaysOff;
    }

    [Fact]
    public void Uses_all_the_remaining_payments_when_that_payment_is_at_least_the_minimum()
    {
        var start = Owing(10000m);
        var r = RepaymentTermSearch.Find(start, 5m, FirstDue, 120, 50m);

        Assert.True(r.Found);
        Assert.Equal(120, r.Count);
        Assert.InRange(r.Payment, 100m, 115m); // about $106 over 10 years at 5%
        Assert.True(PaysOff(start, 5m, r));
    }

    [Fact]
    public void Tries_fewer_payments_until_the_payment_reaches_the_minimum()
    {
        var start = Owing(10000m);
        var r = RepaymentTermSearch.Find(start, 5m, FirstDue, 120, 250m);

        Assert.True(r.Found);
        Assert.InRange(r.Count, 30, 45); // 10,000 at about $250 a month
        Assert.True(r.Payment >= 250m);
        Assert.True(PaysOff(start, 5m, r));
        // One more payment would have dropped the payment below the minimum.
        var more = RepaymentTermSearch.Find(start, 5m, FirstDue, r.Count + 1, 250m);
        Assert.Equal(r.Count + 1 > more.Count ? r.Count : more.Count, r.Count);
    }

    [Fact]
    public void A_balance_smaller_than_the_minimum_uses_the_minimum_and_as_many_payments_as_it_takes()
    {
        var start = Owing(30m);
        var r = RepaymentTermSearch.Find(start, 5m, FirstDue, 120, 50m);

        Assert.True(r.Found);
        Assert.Equal((50m, 1), (r.Payment, r.Count));
    }

    [Fact]
    public void Gives_up_after_the_most_tries_with_the_minimum_payment_and_says_it_was_not_found()
    {
        var start = Owing(10000m);
        var r = RepaymentTermSearch.Find(start, 5m, FirstDue, 120, 250m, maxTries: 2);

        Assert.False(r.Found);
        Assert.Equal(250m, r.Payment);
        Assert.InRange(r.Tries, 1, 3);
        Assert.InRange(r.Count, 1, 120);
    }

    [Fact]
    public void Nothing_left_to_schedule_is_not_found()
    {
        var r = RepaymentTermSearch.Find(Owing(10000m), 5m, FirstDue, 0, 50m);
        Assert.False(r.Found);
    }
}
