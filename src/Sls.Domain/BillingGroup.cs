namespace Sls.Domain;

/// <summary>
/// Loans billed together (Q-96, docs/02-data-model.md "BillingGroup"): one borrower, one lender, one due day, one
/// payment method and bank account. A group payment is split across its active loans by their scheduled payments.
/// </summary>
public class BillingGroup : AuditableEntity
{
    /// <summary>At most this many loans (Q-98): two bill pages of 8.</summary>
    public const int MaxLoans = 16;

    public int BillingGroupId { get; set; }
    public int PersonId { get; set; }               // the borrower of every loan in the group
    public Person Person { get; set; } = null!;
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public byte PaymentDueDay { get; set; }         // 1-28; every loan has it
    public string PaymentMethod { get; set; } = PaymentMethods.PaperBill;
    public string? AchRoutingNumber { get; set; }
    [Sensitive] public byte[]? AchAccountNumber { get; set; } // encrypted
    public string? Description { get; set; }

    public List<Loan> Loans { get; set; } = [];
}

/// <summary>One payment to a billing group: the amount the borrower paid. Each loan's piece is a Payment pointing here.</summary>
public class GroupPayment : AuditableEntity
{
    public int GroupPaymentId { get; set; }
    public int BillingGroupId { get; set; }
    public BillingGroup BillingGroup { get; set; } = null!;
    public decimal TotalAmount { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public DateOnly ProcessedDate { get; set; }
    public string PaymentSource { get; set; } = PaymentSources.Check;
    public string? ApplicationCode { get; set; }   // copied to every piece; null = standard
    public bool IsReversed { get; set; }           // reverses every piece

    public List<Payment> Pieces { get; set; } = [];
}

/// <summary>
/// Splits a group payment across its loans (docs/02-data-model.md, "How a group payment is split"): in proportion
/// to each loan's scheduled payment, each share rounded down to the cent, the cents left over to the loan with the
/// largest scheduled payment. A share bigger than its loan can take is cut to that, and the rest split over the others.
/// </summary>
public static class GroupSplit
{
    /// <param name="Order">Tie-break for the leftover cents among equal scheduled payments: lower goes first (loan open date, then loan number).</param>
    /// <param name="Limit">The most the loan can take: its payoff, or for a single-balance code, that balance.</param>
    public readonly record struct Share(int LoanId, decimal Scheduled, decimal Limit, int Order);

    /// <returns>Each loan's piece, in the order given. Loans that get nothing are included with 0.</returns>
    /// <exception cref="ArgumentException">The amount is more than all the loans can take, or nothing is scheduled.</exception>
    public static IReadOnlyList<(int LoanId, decimal Amount)> Split(decimal amount, IReadOnlyList<Share> loans)
    {
        if (amount <= 0) throw new ArgumentException("Enter the payment amount.");
        var room = loans.Sum(l => Math.Max(0m, l.Limit));
        if (amount > room) throw new ArgumentException($"The payment is more than the {room:C} the group's loans owe on that date.");

        var pieces = loans.ToDictionary(l => l.LoanId, _ => 0m);
        var open = loans.Where(l => l.Limit > 0).ToList();
        var remaining = amount;
        while (remaining > 0)
        {
            var total = open.Sum(l => l.Scheduled);
            if (total <= 0)
            {
                // Nothing scheduled on the loans left (e.g. no terms): share what's left evenly so the money still fits.
                if (open.Count == 0) throw new ArgumentException("None of the group's loans can take a payment.");
                open = open.Select(l => l with { Scheduled = 1m }).ToList();
                total = open.Count;
            }

            var shares = open.ToDictionary(l => l.LoanId, l => Math.Floor(remaining * l.Scheduled / total * 100m) / 100m);
            var leftover = remaining - shares.Values.Sum();
            var largest = open.OrderByDescending(l => l.Scheduled).ThenBy(l => l.Order).First();
            shares[largest.LoanId] += leftover;

            // Loans whose share is more than they can take are filled up, and the rest is shared again among the others.
            var full = open.Where(l => pieces[l.LoanId] + shares[l.LoanId] > l.Limit).ToList();
            if (full.Count == 0)
            {
                foreach (var (id, share) in shares) pieces[id] += share;
                break;
            }
            foreach (var l in full)
            {
                remaining -= l.Limit - pieces[l.LoanId];
                pieces[l.LoanId] = l.Limit;
                open.Remove(l);
            }
        }
        return loans.Select(l => (l.LoanId, pieces[l.LoanId])).ToList();
    }
}
