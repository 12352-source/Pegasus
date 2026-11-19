using Sls.Domain;

namespace Sls.Domain.Tests;

public class CashNonCashRuleTests
{
    [Theory]
    // Midnight cutoff: a day ends at the start of the next calendar day.
    [InlineData("2026-11-05 00:00", "00:00", "2026-11-04", "2026-11-05 00:00")]
    [InlineData("2026-11-05 09:30", "00:00", "2026-11-04", "2026-11-05 00:00")]
    [InlineData("2026-11-05 23:59", "00:00", "2026-11-04", "2026-11-05 00:00")]
    // 17:00 cutoff: the day ends at 5 pm the same day; after that it's the next business day.
    [InlineData("2026-11-05 16:59", "17:00", "2026-11-04", "2026-11-04 17:00")]
    [InlineData("2026-11-05 17:00", "17:00", "2026-11-05", "2026-11-05 17:00")]
    [InlineData("2026-11-05 22:00", "17:00", "2026-11-05", "2026-11-05 17:00")]
    public void The_last_ended_business_day_follows_the_cutoff(string now, string cutoff, string day, string cutoffAt)
    {
        var (ended, at) = CashNonCashRules.LastEndedDay(DateTime.Parse(now), TimeOnly.Parse(cutoff));
        Assert.Equal((DateOnly.Parse(day), DateTime.Parse(cutoffAt)), (ended, at));
    }

    [Theory]
    [InlineData("2026-11-05", "00:00", "2026-11-05 00:00", "2026-11-06 00:00")] // a midnight cutoff ends the day at the next midnight
    [InlineData("2026-11-05", "17:00", "2026-11-04 17:00", "2026-11-05 17:00")]
    [InlineData("2026-11-05", "06:30", "2026-11-04 06:30", "2026-11-05 06:30")]
    public void A_business_day_runs_from_the_previous_cutoff_to_its_own(string day, string cutoff, string start, string end)
    {
        var window = CashNonCashRules.DayWindow(DateOnly.Parse(day), TimeOnly.Parse(cutoff));
        Assert.Equal((DateTime.Parse(start), DateTime.Parse(end)), window);
        // It is the exact inverse of LastEndedDay: the moment the day ends is the end of that day, and a tick later is the next one.
        Assert.Equal(DateOnly.Parse(day), CashNonCashRules.LastEndedDay(window.EndLocal, TimeOnly.Parse(cutoff)).Day);
        Assert.Equal(DateOnly.Parse(day).AddDays(-1), CashNonCashRules.LastEndedDay(window.StartLocal, TimeOnly.Parse(cutoff)).Day);
    }

    [Theory]
    [InlineData(10, 10, true, null)]
    [InlineData(0, 0, false, null)]
    [InlineData(0, 0, true, null)]                                   // a payment and its reversal on the same day
    [InlineData(-1, 0, false, AdviceTypes.NoTransaction)]            // changed with nothing to explain it
    [InlineData(0, 5, true, AdviceTypes.NoBalanceChange)]            // a transaction that didn't reach the balance
    [InlineData(4, 5, true, AdviceTypes.AmountDiffers)]
    [InlineData(4, 0, true, AdviceTypes.AmountDiffers)]              // transactions that net to 0, but the balance moved
    public void Advices_are_classified(double change, double transactions, bool anyTransaction, string? expected) =>
        Assert.Equal(expected, CashNonCashRules.Advice((decimal)change, (decimal)transactions, anyTransaction));
}
