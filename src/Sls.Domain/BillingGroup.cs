namespace Sls.Domain;

/// <summary>
/// Loans billed together (Q-96, docs/02-data-model.md "BillingGroup"): one borrower, one lender, one due day, one
/// payment method and bank account. Every active loan is in one (Q-106). A group payment is split across its active loans by what each was billed.
/// </summary>
public class BillingGroup : AuditableEntity
{
    /// <summary>At most this many loans (Q-98): two bill pages of 8.</summary>
    public const int MaxLoans = 16;

    /// <summary>Q-106: a borrower's repayment groups are numbered 50-74. 75-99 are held back for a deferred status that is billed.</summary>
    public const byte FirstRepaymentNumber = 50, LastRepaymentNumber = 74, LastNumber = 99;

    public int BillingGroupId { get; set; }
    /// <summary>The borrower's number for this group (50-74), unique for the borrower. Printed on the bill's return stub.</summary>
    public byte GroupNumber { get; set; } = FirstRepaymentNumber;
    public int PersonId { get; set; }               // the borrower of every loan in the group
    public Person Person { get; set; } = null!;
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public byte PaymentDueDay { get; set; }         // 1-28; every loan has it
    public string PaymentMethod { get; set; } = PaymentMethods.PaperBill;
    public string? AchRoutingNumber { get; set; }
    [Sensitive] public byte[]? AchAccountNumber { get; set; } // encrypted
    /// <summary>Checking or savings (<see cref="BankAccountTypes"/>): it decides the ACH entry's transaction code. Default Checking.</summary>
    public string AchAccountType { get; set; } = BankAccountTypes.Checking;
    /// <summary>
    /// The effective entry date of the $0 prenote sent for the group's current bank details (R-26, Q-167). Empty = not tested yet. Cleared whenever the details
    /// change or the group leaves ACH, so a changed account is tested again. Set only by the nightly ACH job.
    /// </summary>
    public DateOnly? AchPrenoteDate { get; set; }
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
    public string? AchReturnCode { get; set; }       // the bank's return code when an ACH debit of the group came back (R-112)

    public List<Payment> Pieces { get; set; } = [];
}

/// <summary>
/// Splits a group payment across its loans (docs/02-data-model.md, "How a group payment is split"): in proportion
/// to each loan's weight (its line on the group's latest bill, or its scheduled payment when there's none; Q-106), each
/// share rounded down to the cent, the cents left over to the loan with the largest weight. A share bigger than its loan can take is cut to that, and the rest split over the others.
/// </summary>
public static class GroupSplit
{
    /// <param name="Order">Tie-break for the leftover cents among equal weights: lower goes first (loan open date, then loan number).</param>
    /// <param name="Limit">The most the loan can take: its payoff, or for a single-balance code, that balance.</param>
    public readonly record struct Share(int LoanId, decimal Weight, decimal Limit, int Order);

    /// <summary>
    /// What each loan's share of a payment is worked out from (Q-106): its total due on the group's latest bill. A loan that isn't
    /// on that bill uses its scheduled payment, and so does every loan when there's no bill or the bill's lines are all $0.00.
    /// </summary>
    /// <param name="billed">Each loan's total due on the bill; empty if the group has no bill.</param>
    /// <returns>The weight of each loan, and whether it came from the bill.</returns>
    public static Dictionary<int, (decimal Weight, bool FromBill)> Weights(
        IEnumerable<int> loanIds, IReadOnlyDictionary<int, decimal> billed, IReadOnlyDictionary<int, decimal> scheduled)
    {
        var ids = loanIds.ToList();
        var billTotal = ids.Where(billed.ContainsKey).Sum(id => billed[id]);
        var useBill = billTotal > 0;
        return ids.ToDictionary(id => id, id => useBill && billed.TryGetValue(id, out var due) ? (due, true) : (scheduled.GetValueOrDefault(id), false));
    }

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
            var total = open.Sum(l => l.Weight);
            if (total <= 0)
            {
                // Nothing scheduled on the loans left (e.g. no terms): share what's left evenly so the money still fits.
                if (open.Count == 0) throw new ArgumentException("None of the group's loans can take a payment.");
                open = open.Select(l => l with { Weight = 1m }).ToList();
                total = open.Count;
            }

            var shares = open.ToDictionary(l => l.LoanId, l => Math.Floor(remaining * l.Weight / total * 100m) / 100m);
            var leftover = remaining - shares.Values.Sum();
            var largest = open.OrderByDescending(l => l.Weight).ThenBy(l => l.Order).First();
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
