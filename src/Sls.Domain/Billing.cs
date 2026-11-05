using System.Globalization;

namespace Sls.Domain;

/// <summary>
/// One monthly bill (Q-97, docs/02-data-model.md "BillingStatement"): a billing group's loans, or one loan, for one due
/// date. Never changed once made, except its print status; a re-made bill replaces it.
/// </summary>
public class BillingStatement : AuditableEntity
{
    public int BillingStatementId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public int? BillingGroupId { get; set; }
    public BillingGroup? BillingGroup { get; set; }

    public DateOnly DueDate { get; set; }
    public DateOnly BilledDate { get; set; }
    public DateOnly PeriodStartDate { get; set; }
    public string BillType { get; set; } = BillTypes.Paper;

    public decimal AmountPastDue { get; set; }
    public decimal CurrentDue { get; set; }
    public decimal LateFeesDue { get; set; }
    public decimal TotalDue { get; set; }
    public decimal PaymentsReceived { get; set; }
    public decimal PrincipalPaid { get; set; }
    public decimal InterestPaid { get; set; }
    public decimal FeesPaid { get; set; }
    public DateOnly? LastPaymentDate { get; set; }
    public DateOnly? AchDebitDate { get; set; }

    public int? PersonAddressId { get; set; }
    public PersonAddress? PersonAddress { get; set; }
    public int? BillMessageId { get; set; }
    public BillMessage? BillMessage { get; set; }
    public string TemplateCode { get; set; } = "";
    public int TemplateVersion { get; set; }
    [NotAudited] public byte[] PdfContent { get; set; } = [];
    public string PrintStatus { get; set; } = BillPrintStatuses.Ready;
    /// <summary>Why it's HELD, e.g. the address is returned mail.</summary>
    public string? HeldReason { get; set; }
    public int? ReplacesBillingStatementId { get; set; }

    public List<BillingStatementLoan> Loans { get; set; } = [];
}

/// <summary>One loan on a bill, in the order printed. Unique per loan and due date: a loan is billed once per due date.</summary>
public class BillingStatementLoan : AuditableEntity
{
    public int BillingStatementLoanId { get; set; }
    public int BillingStatementId { get; set; }
    public BillingStatement BillingStatement { get; set; } = null!;
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    /// <summary>The bill's due date. Cleared (null) when the bill is replaced, so the re-made bill can take its place.</summary>
    public DateOnly? DueDate { get; set; }
    public byte Sequence { get; set; }

    public decimal Installment { get; set; }
    public decimal AmountPastDue { get; set; }
    public decimal CurrentDue { get; set; }
    public decimal LateFeesDue { get; set; }
    public decimal TotalDue { get; set; }
    public decimal InterestRate { get; set; }
    public decimal PrincipalBalance { get; set; }
    public decimal InterestAccrued { get; set; }
    public decimal PaymentsReceived { get; set; }
    public decimal PrincipalPaid { get; set; }
    public decimal InterestPaid { get; set; }
    public decimal FeesPaid { get; set; }
    public DateOnly NextPaymentDueDate { get; set; }
}

/// <summary>A message printed in the bill's Account Messages box, for a lender (and optionally one program) for a date range.</summary>
public class BillMessage : AuditableEntity
{
    public int BillMessageId { get; set; }
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public string? LoanTypeCode { get; set; }   // null = all the lender's programs
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
}

/// <summary>The rules for monthly bills (Q-97, Q-98; docs/02-data-model.md, "The billing run").</summary>
public static class BillRules
{
    public const byte DefaultBillDaysBeforeDue = 21, MinBillDaysBeforeDue = 1, MaxBillDaysBeforeDue = 25;
    public const int LoansPerPage = 8, MaxLoans = 16;

    /// <summary>
    /// The due date a bill made on <paramref name="billedDate"/> is for: the loan's first schedule date after it. Walks the
    /// schedule from the loan's next due date (a loan that's behind), or back from it (a loan that's paid ahead).
    /// </summary>
    public static DateOnly DueDateToBill(IDueSchedule schedule, IEnumerable<DateOnly> scheduleDates, DateOnly nextDue, DateOnly billedDate)
    {
        if (nextDue > billedDate)
        {
            // Paid ahead (or due soon): the schedule's first date after the billed date, if one comes before the next due date.
            var dates = scheduleDates.ToList();
            var between = dates.Where(d => d > billedDate && d < nextDue).ToList();
            if (between.Count > 0) return between.Min();
            // Past the schedule's last payment, due dates carry on monthly: step back to the first one after the billed date.
            var last = dates.Count > 0 ? dates.Max() : DateOnly.MinValue;
            var date = nextDue;
            while (date.AddMonths(-1) > billedDate && date.AddMonths(-1) > last) date = date.AddMonths(-1);
            return date;
        }
        var due = nextDue;
        while (due <= billedDate) due = schedule.NextDueAfter(due);
        return due;
    }

    public readonly record struct LoanFigures(decimal Installment, decimal PastDue, decimal Current, decimal LateFees)
    {
        public decimal Total => PastDue + Current + LateFees;
    }

    /// <summary>
    /// A loan's amounts on a bill for <paramref name="dueDate"/>: past due is every due date before it that hasn't been
    /// paid (its scheduled payments, less the partial payment); current is this due date's installment, less the
    /// partial payment if nothing is past due; a paid-ahead loan owes nothing this month. Late fees are what's unpaid.
    /// </summary>
    public static LoanFigures FiguresFor(IDueSchedule schedule, DateOnly dueDate, DateOnly nextDue, decimal partial, decimal lateFeesDue)
    {
        var installment = schedule.AmountDue(dueDate);
        var fees = Math.Max(0m, lateFeesDue);
        if (nextDue > dueDate) return new(installment, 0m, 0m, fees);
        if (nextDue == dueDate) return new(installment, 0m, Math.Max(0m, installment - partial), fees);

        var missed = 0m;
        for (var d = nextDue; d < dueDate; d = schedule.NextDueAfter(d)) missed += schedule.AmountDue(d);
        return new(installment, Math.Max(0m, missed - partial), installment, fees);
    }

    /// <summary>The bill pages' "PAGE n OF m" labels: 8 loans fit on one bill page; the information page comes last.</summary>
    public static int PageCount(int loans) => (loans > LoansPerPage ? 2 : 1) + 1;

    public static string PageLabel(int page, int pages) => $"PAGE {page} OF {pages}";

    public static string Money(decimal amount) => amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));
    public static string Date(DateOnly date) => date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
    public static string Rate(decimal percent) => percent.ToString("0.000######", CultureInfo.InvariantCulture) + "%";

    public static readonly IReadOnlyList<string> LoanRowFields =
        ["LoanNumber", "Program", "Status", "Owner", "MonthlyInstallment", "InterestRate", "Balance", "AmountPastDue", "TotalAmountDue"];

    /// <summary>The field names a bill template may use (docs/02-data-model.md, "Bill template fields"). Others are refused on upload.</summary>
    public static readonly IReadOnlySet<string> TemplateFields = BuildFields();

    /// <summary>A template must have these, or a bill can't be paid or matched to the borrower.</summary>
    public static readonly IReadOnlyList<string> RequiredTemplateFields =
        ["Bill.Account.Number", "Bill.Statement.DateDue", "Bill.Summary.TotalAmountDue", "Bill.Customer.MailingAddress", "Bill.Loans.Loan1.LoanNumber"];

    private static HashSet<string> BuildFields()
    {
        var fields = new HashSet<string>(StringComparer.Ordinal)
        {
            "Bill.Statement.PageNumber", "Bill.Statement.PageNumber.Page2",
            "Bill.Customer.Name", "Bill.Customer.Name.Page2",
            "Bill.Account.Number", "Bill.Account.Number.Coupon", "Bill.Account.Number.Page2",
            "Bill.Statement.DateBilled", "Bill.Statement.DateBilled.Page2",
            "Bill.Statement.DateDue", "Bill.Statement.DateDue.Coupon", "Bill.Statement.DateDue.Page2",
            "Bill.Summary.LastPaymentDate", "Bill.Summary.PrincipalPaid", "Bill.Summary.InterestPaid", "Bill.Summary.FeesPaid",
            "Bill.Summary.PaymentsReceived", "Bill.Summary.BillType", "Bill.Summary.AmountPastDue", "Bill.Summary.CurrentDue",
            "Bill.Summary.PrincipalInterestDue", "Bill.Summary.LateFees", "Bill.Summary.TotalAmountDue",
            "Bill.Payment.PaymentAmount", "Bill.Customer.MailingAddress", "Bill.Payment.MailingAddress",
            "Bill.Messages.Title", "Bill.Messages.Body", "Bill.Servicer.Phone", "Bill.Servicer.Website", "Bill.Payment.RoutingCode",
            "Bill.Messages.AdditionalInstructions",
        };
        for (var i = 1; i <= LoansPerPage; i++)
            foreach (var f in LoanRowFields) fields.Add($"Bill.Loans.Loan{i}.{f}");
        return fields;
    }
}
