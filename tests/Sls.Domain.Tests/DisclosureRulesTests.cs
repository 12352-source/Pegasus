namespace Sls.Domain.Tests;

/// <summary>docs/02-data-model.md, "The disclosure run" (Q-89): the repayment schedule table and the generated text.</summary>
public class DisclosureRulesTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static IEnumerable<(DateOnly, decimal)> Monthly(DateOnly first, int count, decimal amount) =>
        Enumerable.Range(0, count).Select(i => (first.AddMonths(i), amount));

    [Fact]
    public void Two_loans_payments_add_up_by_month_and_step_down_when_one_pays_off()
    {
        // $100 for 10 months and $50 for 4 months, both on the 1st, each with a smaller last payment.
        var payments = Monthly(D(2026, 11, 1), 9, 100m).Append((D(2027, 8, 1), 40m))
            .Concat(Monthly(D(2026, 11, 1), 3, 50m)).Append((D(2027, 2, 1), 10m));
        var rows = DisclosureRules.ScheduleTable(payments);
        Assert.Equal(
            [new(3, "$150.00", D(2026, 11, 1)), new(1, "$110.00", D(2027, 2, 1)), new(5, "$100.00", D(2027, 3, 1)), new(1, "$40.00", D(2027, 8, 1))],
            rows);
    }

    [Fact]
    public void Loans_due_on_different_days_share_a_month_and_more_than_six_lines_end_with_a_range()
    {
        var rows = DisclosureRules.ScheduleTable(Monthly(D(2026, 11, 1), 3, 100m).Concat(Monthly(D(2026, 11, 15), 3, 20m)));
        Assert.Equal([new DisclosureRules.ScheduleRow(3, "$120.00", D(2026, 11, 1))], rows);

        var stepping = Enumerable.Range(0, 8).Select(i => (D(2026, 11, 1).AddMonths(i), 100m + i)); // a different amount each month
        rows = DisclosureRules.ScheduleTable(stepping);
        Assert.Equal(DisclosureRules.ScheduleRows, rows.Count);
        Assert.Equal(new DisclosureRules.ScheduleRow(3, "$105.00 to $107.00", D(2027, 4, 1)), rows[^1]);
    }

    [Fact]
    public void Period_term_and_late_fee_text()
    {
        Assert.Equal("Monthly, due on the 1st of each month", DisclosureRules.PaymentPeriod([D(2026, 11, 1), D(2026, 12, 1)]));
        Assert.Equal("Monthly, due on the 2nd and 23rd of each month", DisclosureRules.PaymentPeriod([D(2026, 11, 23), D(2026, 11, 2)]));
        Assert.Equal("11th", DisclosureRules.Ordinal(11));
        Assert.Equal("120 months", DisclosureRules.LoanTerm(D(2026, 11, 1), D(2036, 10, 1)));
        Assert.Equal("1 month", DisclosureRules.LoanTerm(D(2026, 11, 1), D(2026, 11, 1)));

        Assert.Equal("No late fees.", DisclosureRules.LateFeeText(new LoanProgram { LateFeeType = LateFeeTypes.None }));
        Assert.Equal("Late fee: $15.00 when a payment is late.", DisclosureRules.LateFeeText(new LoanProgram { LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 15m }));
        Assert.Equal("Late fee: 5% of the scheduled payment (at least $5.00, at most $25.00) when a payment is late.",
            DisclosureRules.LateFeeText(new LoanProgram { LateFeeType = LateFeeTypes.Percent, LateFeeValue = 5m, LateFeeMinimum = 5m, LateFeeMaximum = 25m }));
    }
}
