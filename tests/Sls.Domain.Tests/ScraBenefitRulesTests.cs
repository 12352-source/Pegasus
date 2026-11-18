namespace Sls.Domain.Tests;

/// <summary>Which dates an SCRA benefit covers (docs/02-data-model.md, "SCRA benefit on a loan", Q-92).</summary>
public class ScraBenefitRulesTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    [Fact]
    public void A_benefit_covers_its_start_through_its_end_and_with_no_end_everything_after()
    {
        (DateOnly, DateOnly?)[] benefits = [(D(3, 20), D(4, 20))];
        Assert.False(ScraBenefitRules.Covers(benefits, D(3, 19)));
        Assert.True(ScraBenefitRules.Covers(benefits, D(3, 20)));
        Assert.True(ScraBenefitRules.Covers(benefits, D(4, 1)));
        Assert.True(ScraBenefitRules.Covers(benefits, D(4, 20)));
        Assert.False(ScraBenefitRules.Covers(benefits, D(4, 21)));
        Assert.True(ScraBenefitRules.Covers([(D(6, 1), null)], new DateOnly(2030, 1, 1)));
        Assert.False(ScraBenefitRules.Covers([], D(4, 1)));
    }

    [Fact]
    public void Two_benefits_overlap_when_they_share_a_day()
    {
        Assert.True(ScraBenefitRules.Overlap((D(3, 1), D(4, 1)), (D(4, 1), D(5, 1)))); // the same day
        Assert.False(ScraBenefitRules.Overlap((D(3, 1), D(4, 1)), (D(4, 2), D(5, 1))));
        Assert.True(ScraBenefitRules.Overlap((D(3, 1), null), (D(8, 1), D(9, 1)))); // no end: open-ended
        Assert.False(ScraBenefitRules.Overlap((D(6, 1), D(7, 1)), (D(3, 1), D(5, 1))));
    }
}
