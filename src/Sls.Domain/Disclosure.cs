using System.Globalization;

namespace Sls.Domain;

/// <summary>
/// A Loan Repayment Disclosure (Q-89, docs/02-data-model.md "RepaymentDisclosure"): the "Loan Conversion to Repay" letter
/// for one borrower's loans with one lender. Made by the nightly letter run for new loans and changed terms, or asked for
/// by staff (saved as REQUESTED, then made by the next run). Never changed once made, except its print status.
/// </summary>
public class RepaymentDisclosure : AuditableEntity
{
    public int RepaymentDisclosureId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public int? BillingGroupId { get; set; }
    public BillingGroup? BillingGroup { get; set; }

    /// <summary>Why it was made: NEW loans, changed TERMS, or a staff REQUEST.</summary>
    public string Reason { get; set; } = DisclosureReasons.NewLoans;
    /// <summary>For a staff request: the loan it was asked for on (the run covers its whole billing group).</summary>
    public int? RequestedLoanId { get; set; }
    public string Status { get; set; } = DisclosurePrintStatuses.Ready;
    /// <summary>Why it's HELD, e.g. the address is returned mail.</summary>
    public string? HeldReason { get; set; }

    // Filled in when it's made (empty while REQUESTED).
    public DateOnly? DisclosureDate { get; set; }
    public int? PersonAddressId { get; set; }
    public PersonAddress? PersonAddress { get; set; }
    public string? TemplateCode { get; set; }
    public int? TemplateVersion { get; set; }
    public decimal? AmountPaidToBorrower { get; set; }   // the loans' principal
    public decimal? InitialFinanceCharges { get; set; }  // unpaid interest + late fees
    public decimal? AmountFinanced { get; set; }         // the two together: everything owed
    public decimal? FinanceCharge { get; set; }
    public decimal? TotalOfPayments { get; set; }
    public decimal? AnnualPercentageRate { get; set; }   // percent, of all the loans' payments together
    public int? NumberOfPayments { get; set; }
    public DateOnly? FirstPaymentDate { get; set; }
    public DateOnly? FinalPaymentDate { get; set; }
    [NotAudited] public byte[]? PdfContent { get; set; }

    public List<RepaymentDisclosureLoan> Loans { get; set; } = [];

    /// <summary>Printed in the Document ID box.</summary>
    public string DocumentId => $"RD-{RepaymentDisclosureId:D8}";
}

/// <summary>One loan on a disclosure, in the order printed, with its own figures.</summary>
public class RepaymentDisclosureLoan : AuditableEntity
{
    public int RepaymentDisclosureLoanId { get; set; }
    public int RepaymentDisclosureId { get; set; }
    public RepaymentDisclosure RepaymentDisclosure { get; set; } = null!;
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public byte Sequence { get; set; }

    public decimal InterestRate { get; set; }
    public decimal PrincipalBalance { get; set; }
    public decimal InterestAndFees { get; set; }
    public decimal AmountPastDue { get; set; }
    public decimal TotalDue { get; set; }
    public DateOnly PaymentDueDate { get; set; }
    public decimal AmountFinanced { get; set; }
    public decimal FinanceCharge { get; set; }
    public decimal TotalOfPayments { get; set; }
    public decimal AnnualPercentageRate { get; set; }
}

/// <summary>The rules for the Loan Repayment Disclosure (Q-89; docs/02-data-model.md "The disclosure run").</summary>
public static class DisclosureRules
{
    public const int LoansPerPage = 8, MaxLoans = 16, ScheduleRows = 6;

    public static readonly IReadOnlyList<string> LoanRowFields = ["LoanNumber", "LoanType", "InterestRate", "Balance", "PastDue", "TotalDue"];
    public static readonly IReadOnlyList<string> ScheduleRowFields = ["NumberOfPayments", "AmountOfPayment", "BeginningOn"];

    /// <summary>The field names a disclosure template may use. Others are refused on upload.</summary>
    public static readonly IReadOnlySet<string> TemplateFields = BuildFields();

    /// <summary>A template must have these, or the disclosure doesn't say what it must.</summary>
    public static readonly IReadOnlyList<string> RequiredTemplateFields =
    [
        "TILA.Borrower.Name", "TILA.Borrower.Address", "TILA.AmountFinanced", "TILA.FinanceCharge", "TILA.TotalOfPayments", "TILA.APR",
        "TILA.Repayment.Row1.NumberOfPayments", "TILA.Repayment.Row1.AmountOfPayment", "TILA.Repayment.Row1.BeginningOn",
        "TILA.Loans.Loan1.LoanNumber",
    ];

    private static HashSet<string> BuildFields()
    {
        var fields = new HashSet<string>(StringComparer.Ordinal)
        {
            "TILA.Borrower.Name", "TILA.Borrower.Id", "TILA.Borrower.Address", "TILA.Creditor.Name", "TILA.Creditor.Address",
            "TILA.TotalLoanAmount", "TILA.InterestRate", "TILA.FinanceCharge", "TILA.TotalOfPayments",
            "TILA.Itemization.AmountPaidToBorrower", "TILA.Itemization.InitialFinanceCharges", "TILA.AmountFinanced",
            "TILA.Rate.Type", "TILA.APR", "TILA.Rate.Description", "TILA.Fees.Description",
            "TILA.Repayment.PaymentPeriod", "TILA.Repayment.LoanTerm", "TILA.Repayment.FirstPaymentDate", "TILA.Repayment.AdditionalTerms",
            "TILA.Borrower.Name.Page2", "TILA.Borrower.Id.Page2", "TILA.DisclosureDate.Page2", "TILA.Borrower.Address.Page2",
            "TILA.Loans.TotalBalance", "TILA.Loans.TotalPastDue", "TILA.Loans.TotalAmountDue", "TILA.Loans.PaymentDueDate",
            "TILA.Loans.AdditionalInformation", "TILA.Creditor.Phone", "TILA.Creditor.Website", "TILA.DocumentId",
        };
        for (var i = 1; i <= ScheduleRows; i++)
            foreach (var f in ScheduleRowFields) fields.Add($"TILA.Repayment.Row{i}.{f}");
        for (var i = 1; i <= LoansPerPage; i++)
            foreach (var f in LoanRowFields) fields.Add($"TILA.Loans.Loan{i}.{f}");
        return fields;
    }

    /// <summary>One line of the "Estimated repayment schedule" table: so many payments of an amount, from a date.</summary>
    public sealed record ScheduleRow(int Count, string Amount, DateOnly BeginningOn);

    /// <summary>
    /// The schedule table for all the loans' payments together. Payments in the same month are added up (a group's loans share
    /// a due day; same-day new loans may not), then months in a row with the same total make one line. More lines than the
    /// form has: the last line covers the rest, with the range of amounts.
    /// </summary>
    public static List<ScheduleRow> ScheduleTable(IEnumerable<(DateOnly Date, decimal Amount)> payments)
    {
        var months = payments.GroupBy(p => (p.Date.Year, p.Date.Month)).OrderBy(g => g.Key)
            .Select(g => (First: g.Min(p => p.Date), Amount: g.Sum(p => p.Amount))).ToList();
        var runs = new List<(int Count, decimal Amount, DateOnly From)>();
        foreach (var m in months)
        {
            if (runs.Count > 0 && runs[^1].Amount == m.Amount) runs[^1] = (runs[^1].Count + 1, m.Amount, runs[^1].From);
            else runs.Add((1, m.Amount, m.First));
        }
        var rows = runs.Take(runs.Count > ScheduleRows ? ScheduleRows - 1 : ScheduleRows).Select(r => new ScheduleRow(r.Count, Money(r.Amount), r.From)).ToList();
        if (runs.Count > ScheduleRows)
        {
            var rest = runs.Skip(ScheduleRows - 1).ToList();
            rows.Add(new ScheduleRow(rest.Sum(r => r.Count), $"{Money(rest.Min(r => r.Amount))} to {Money(rest.Max(r => r.Amount))}", rest[0].From));
        }
        return rows;
    }

    /// <summary>"Monthly, due on the 15th of each month" (or the days, when the loans' due days differ).</summary>
    public static string PaymentPeriod(IEnumerable<DateOnly> dueDates)
    {
        var days = dueDates.Select(d => d.Day).Distinct().Order().Select(Ordinal).ToList();
        return days.Count == 0 ? "Monthly" : $"Monthly, due on the {string.Join(" and ", days)} of each month";
    }

    /// <summary>From the first payment's month to the last's, counted in months.</summary>
    public static string LoanTerm(DateOnly first, DateOnly last)
    {
        var months = (last.Year - first.Year) * 12 + last.Month - first.Month + 1;
        return months == 1 ? "1 month" : $"{months} months";
    }

    /// <summary>The late fee sentence for a program (docs/02-data-model.md, LoanProgram late fee).</summary>
    public static string LateFeeText(LoanProgram p)
    {
        if (p.LateFeeType == LateFeeTypes.None) return "No late fees.";
        var amount = p.LateFeeType == LateFeeTypes.Fixed
            ? Money(p.LateFeeValue)
            : p.LateFeeValue.ToString("0.###", CultureInfo.InvariantCulture) + "% of the scheduled payment";
        var limits = new List<string>();
        if (p.LateFeeMinimum is { } min) limits.Add($"at least {Money(min)}");
        if (p.LateFeeMaximum is { } max) limits.Add($"at most {Money(max)}");
        return $"Late fee: {amount}{(limits.Count > 0 ? $" ({string.Join(", ", limits)})" : "")} when a payment is late.";
    }

    public static string Ordinal(int day) => day + (day % 100 is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    public static string Money(decimal amount) => BillRules.Money(amount);
    public static string Date(DateOnly date) => BillRules.Date(date);
    public static string Rate(decimal percent) => BillRules.Rate(percent);
}

public static class DisclosureReasons
{
    public const string NewLoans = "NEW", Terms = "TERMS", Request = "REQUEST";
    public static readonly string[] All = [NewLoans, Terms, Request];
}

/// <summary>
/// A disclosure's place in printing. REQUESTED: staff asked; the next nightly run makes it. HELD: made, but not put in the
/// print folder (no usable address).
/// </summary>
public static class DisclosurePrintStatuses
{
    public const string Requested = "REQUESTED", Ready = "READY", Printed = "PRINTED", Mailed = "MAILED", Held = "HELD";
    public static readonly string[] All = [Requested, Ready, Printed, Mailed, Held];
}
