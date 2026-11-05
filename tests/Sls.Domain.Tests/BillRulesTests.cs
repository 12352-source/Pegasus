namespace Sls.Domain.Tests;

/// <summary>docs/02-data-model.md, "The billing run" (Q-97): which due date a bill is for, and what it says is owed.</summary>
public class BillRulesTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    // $100 on the 1st, 12 payments from 2026-11-01 (last 2027-10-01).
    private static readonly RepaymentSchedule Schedule = RepaymentSchedule.Build([new TermStep(1, 7, 100m, 12, D(2026, 11, 1))]);

    private static DateOnly DueFor(DateOnly nextDue, DateOnly billed) =>
        BillRules.DueDateToBill(Schedule, Schedule.Payments.Select(p => p.DueDate), nextDue, billed);

    [Fact]
    public void The_bill_is_for_the_first_due_date_after_the_billed_date()
    {
        Assert.Equal(D(2026, 11, 1), DueFor(D(2026, 11, 1), D(2026, 10, 11))); // on time
        Assert.Equal(D(2026, 12, 1), DueFor(D(2026, 11, 1), D(2026, 11, 10))); // behind: Nov 1 missed
        Assert.Equal(D(2026, 12, 1), DueFor(D(2027, 1, 1), D(2026, 11, 10)));  // paid ahead to Jan 1
        Assert.Equal(D(2027, 12, 1), DueFor(D(2028, 3, 1), D(2027, 11, 10)));  // past the schedule's end, due dates carry on monthly
        Assert.Equal(D(2027, 12, 1), DueFor(D(2027, 10, 1), D(2027, 11, 10))); // behind past the end
    }

    [Fact]
    public void Past_due_is_the_missed_payments_less_the_partial_and_paid_ahead_owes_nothing()
    {
        Assert.Equal((100m, 0m, 100m, 100m), Figures(D(2026, 11, 1), D(2026, 11, 1), partial: 0m));
        Assert.Equal((100m, 0m, 60m, 60m), Figures(D(2026, 11, 1), D(2026, 11, 1), partial: 40m)); // $40 already paid toward it
        Assert.Equal((100m, 100m, 100m, 200m), Figures(D(2026, 12, 1), D(2026, 11, 1), partial: 0m)); // Nov missed
        Assert.Equal((100m, 160m, 100m, 260m), Figures(D(2027, 1, 1), D(2026, 11, 1), partial: 40m)); // Nov and Dec missed, $40 partial
        Assert.Equal((100m, 0m, 0m, 0m), Figures(D(2026, 12, 1), D(2027, 1, 1), partial: 0m)); // paid ahead

        // Unpaid late fees are added to the total (Q-97), even for a paid-ahead loan.
        var f = BillRules.FiguresFor(Schedule, D(2026, 12, 1), D(2027, 1, 1), 0m, 15m);
        Assert.Equal((0m, 15m, 15m), (f.Current, f.LateFees, f.Total));
    }

    private static (decimal Installment, decimal PastDue, decimal Current, decimal Total) Figures(DateOnly due, DateOnly nextDue, decimal partial)
    {
        var f = BillRules.FiguresFor(Schedule, due, nextDue, partial, 0m);
        return (f.Installment, f.PastDue, f.Current, f.Total);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(8, 2)]
    [InlineData(9, 3)]
    [InlineData(16, 3)]
    public void Up_to_8_loans_fit_one_bill_page(int loans, int pages) => Assert.Equal(pages, BillRules.PageCount(loans));
}
