namespace Sls.Domain.Tests;

/// <summary>The examples in docs/02-data-model.md, "How a group payment is split" (Q-96).</summary>
public class GroupSplitTests
{
    private static GroupSplit.Share Loan(int id, decimal scheduled, decimal limit = 100_000m, int order = 0) => new(id, scheduled, limit, order);

    private static decimal[] Amounts(decimal amount, params GroupSplit.Share[] loans) =>
        GroupSplit.Split(amount, loans).Select(p => p.Amount).ToArray();

    [Theory]
    [InlineData(150, 100, 50)]
    [InlineData(90, 60, 30)]
    [InlineData(100, 66.67, 33.33)] // 66.66 + 33.33 = 99.99: the cent left over goes to A, the larger payment
    public void Shares_follow_the_scheduled_payments(decimal amount, decimal a, decimal b) =>
        Assert.Equal([a, b], Amounts(amount, Loan(1, 100m), Loan(2, 50m)));

    [Fact]
    public void Leftover_cents_go_to_the_largest_scheduled_payment_then_the_first_loan()
    {
        // Three equal loans: $33.33 each and one cent over, which goes to the first (opened first).
        Assert.Equal([33.34m, 33.33m, 33.33m], Amounts(100m, Loan(1, 50m, order: 0), Loan(2, 50m, order: 1), Loan(3, 50m, order: 2)));
        // The largest scheduled payment wins over the order.
        Assert.Equal([33.33m, 33.34m, 33.33m], Amounts(100m, Loan(1, 50m, order: 0), Loan(2, 50.01m, order: 1), Loan(3, 50m, order: 2)));
    }

    [Fact]
    public void A_share_bigger_than_the_payoff_pays_that_loan_off_and_the_rest_goes_to_the_others()
    {
        // B's $50 share is cut to its $20 payoff; the $30 left goes to A.
        Assert.Equal([130m, 20m], Amounts(150m, Loan(1, 100m), Loan(2, 50m, limit: 20m)));
        // Three loans: C can take $5; the $45 over is split 2:1 between A and B.
        Assert.Equal([110m, 55m, 5m], Amounts(170m, Loan(1, 100m), Loan(2, 50m), Loan(3, 20m, limit: 5m)));
        // A loan that owes nothing gets nothing.
        Assert.Equal([0m, 75m], Amounts(75m, Loan(1, 100m, limit: 0m), Loan(2, 50m)));
    }

    [Fact]
    public void More_than_the_whole_group_owes_is_refused()
    {
        var ex = Assert.Throws<ArgumentException>(() => Amounts(100.01m, Loan(1, 100m, limit: 60m), Loan(2, 50m, limit: 40m)));
        Assert.Contains("$100.00", ex.Message);
        Assert.Equal([60m, 40m], Amounts(100m, Loan(1, 100m, limit: 60m), Loan(2, 50m, limit: 40m)));
    }

    [Fact]
    public void Loans_are_weighted_by_their_line_on_the_bill_and_by_scheduled_payment_where_there_is_none()
    {
        var scheduled = new Dictionary<int, decimal> { [1] = 100m, [2] = 50m, [3] = 25m };
        // A is $200 past due plus $100 current; B is billed $50; C joined after the bill was made.
        var billed = new Dictionary<int, decimal> { [1] = 300m, [2] = 50m };
        var weights = GroupSplit.Weights([1, 2, 3], billed, scheduled);
        Assert.Equal([(300m, true), (50m, true), (25m, false)], [weights[1], weights[2], weights[3]]);

        // No bill yet, or a bill with nothing due on it: everyone goes by scheduled payment.
        Assert.All(GroupSplit.Weights([1, 2, 3], new Dictionary<int, decimal>(), scheduled).Values, w => Assert.False(w.FromBill));
        Assert.Equal([100m, 50m, 25m], GroupSplit.Weights([1, 2, 3], new Dictionary<int, decimal> { [1] = 0m, [2] = 0m }, scheduled).Values.Select(w => w.Weight));
    }

    [Fact]
    public void A_loan_that_is_behind_gets_a_bigger_share_because_its_bill_is_bigger()
    {
        var weights = GroupSplit.Weights([1, 2], new Dictionary<int, decimal> { [1] = 300m, [2] = 50m }, new Dictionary<int, decimal> { [1] = 100m, [2] = 50m });
        var shares = new[] { new GroupSplit.Share(1, weights[1].Weight, 100_000m, 0), new GroupSplit.Share(2, weights[2].Weight, 100_000m, 1) };
        Assert.Equal([300m, 50m], GroupSplit.Split(350m, shares).Select(p => p.Amount)); // 300 / 350 of a payment
        Assert.Equal([150m, 25m], GroupSplit.Split(175m, shares).Select(p => p.Amount));
    }

    [Fact]
    public void The_pieces_always_add_up_to_the_payment()
    {
        var loans = new[] { Loan(1, 123.45m, 900m, 0), Loan(2, 67.89m, 31.07m, 1), Loan(3, 10.01m, 5000m, 2), Loan(4, 0.5m, 2.22m, 3) };
        foreach (var amount in new[] { 0.01m, 0.03m, 1m, 99.99m, 201.85m, 777.77m, 1500m })
            Assert.Equal(amount, Amounts(amount, loans).Sum());
    }
}
