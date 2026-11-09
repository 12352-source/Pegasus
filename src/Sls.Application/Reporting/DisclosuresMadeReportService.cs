using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <summary>The Truth in Lending figures on a disclosure, or added up.</summary>
public sealed record DisclosureAmounts(decimal AmountFinanced, decimal FinanceCharge, decimal TotalOfPayments)
{
    public static readonly DisclosureAmounts Zero = new(0, 0, 0);
    public static DisclosureAmounts operator +(DisclosureAmounts a, DisclosureAmounts b) =>
        new(a.AmountFinanced + b.AmountFinanced, a.FinanceCharge + b.FinanceCharge, a.TotalOfPayments + b.TotalOfPayments);
}

public sealed record DisclosureMadeLoan(int LoanId, string LoanNumber, decimal InterestRate, decimal PrincipalBalance, decimal InterestAndFees,
    decimal AnnualPercentageRate, DisclosureAmounts Amounts);

public sealed record DisclosureMadeLine(
    int RepaymentDisclosureId, string DocumentId, string LenderCode, string LenderName, string AccountNumber, string BorrowerName, int? BillingGroupId, byte? GroupNumber,
    string Reason, string Status, string? HeldReason, DateOnly? FirstPaymentDate, int? NumberOfPayments, decimal AnnualPercentageRate,
    DisclosureAmounts Amounts, IReadOnlyList<DisclosureMadeLoan> Loans);

/// <summary>One lender and reason's disclosures for the day.</summary>
public sealed record DisclosuresMadeSummaryLine(string LenderCode, string LenderName, string Reason, int Disclosures, int Loans, int Held, DisclosureAmounts Amounts);

/// <param name="StillRequested">Disclosures staff asked for that the nightly run hasn't made yet (any day), for the lender chosen.</param>
public sealed record DisclosuresMadeReport(DateOnly DisclosureDate, string? LenderCode, IReadOnlyList<DisclosuresMadeSummaryLine> Summary,
    IReadOnlyList<DisclosureMadeLine> Disclosures, int StillRequested)
{
    public DisclosuresMadeSummaryLine Total => new("", "Total", "", Summary.Sum(s => s.Disclosures), Summary.Sum(s => s.Loans), Summary.Sum(s => s.Held),
        Summary.Aggregate(DisclosureAmounts.Zero, (sum, s) => sum + s.Amounts));
}

/// <summary>
/// Reports › Disclosures Made (R-61, docs/09-reports.md): the Loan Repayment Disclosures made on one day by the nightly letter run
/// (new loans, changed terms and staff requests), for every lender or one. Open to anyone who can see the Repayment Disclosures page.
/// </summary>
public class DisclosuresMadeReportService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanViewPage(FieldCatalog.RepaymentDisclosuresPage);

    public async Task<List<LenderChoice>> LendersAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode).Select(l => new LenderChoice(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    /// <summary>The most recent day disclosures were made, the page's starting day. Nothing if none has been made yet.</summary>
    public async Task<DateOnly?> LatestDateAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RepaymentDisclosures.MaxAsync(d => d.DisclosureDate, ct);
    }

    /// <param name="lenderId">Nothing: every lender.</param>
    public async Task<DisclosuresMadeReport> GetAsync(DateOnly day, int? lenderId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.RepaymentDisclosures.AsNoTracking().Where(d => d.DisclosureDate == day && d.Status != DisclosurePrintStatuses.Requested);
        var waiting = db.RepaymentDisclosures.Where(d => d.Status == DisclosurePrintStatuses.Requested);
        if (lenderId is { } id)
        {
            query = query.Where(d => d.LenderId == id);
            waiting = waiting.Where(d => d.LenderId == id);
        }
        var rows = await query
            .Select(d => new
            {
                d.RepaymentDisclosureId, d.Lender.LenderCode, d.Lender.LenderName, d.Person.AccountNumber, Name = d.Person.FirstName + " " + d.Person.LastName,
                d.BillingGroupId, GroupNumber = d.BillingGroup == null ? (byte?)null : d.BillingGroup.GroupNumber, d.Reason, d.Status, d.HeldReason, d.FirstPaymentDate, d.NumberOfPayments, d.AnnualPercentageRate,
                d.AmountFinanced, d.FinanceCharge, d.TotalOfPayments,
                Loans = d.Loans.OrderBy(l => l.Sequence).Select(l => new
                {
                    l.LoanId, l.Loan.LoanNumber, l.InterestRate, l.PrincipalBalance, l.InterestAndFees, l.AnnualPercentageRate,
                    l.AmountFinanced, l.FinanceCharge, l.TotalOfPayments,
                }).ToList(),
            })
            .ToListAsync(ct);

        var disclosures = rows
            .Select(d => new DisclosureMadeLine(d.RepaymentDisclosureId, new RepaymentDisclosure { RepaymentDisclosureId = d.RepaymentDisclosureId }.DocumentId,
                d.LenderCode, d.LenderName, d.AccountNumber, d.Name, d.BillingGroupId, d.GroupNumber, d.Reason, d.Status, d.HeldReason, d.FirstPaymentDate, d.NumberOfPayments,
                d.AnnualPercentageRate ?? 0m, new DisclosureAmounts(d.AmountFinanced ?? 0m, d.FinanceCharge ?? 0m, d.TotalOfPayments ?? 0m),
                d.Loans.Select(l => new DisclosureMadeLoan(l.LoanId, l.LoanNumber, l.InterestRate, l.PrincipalBalance, l.InterestAndFees, l.AnnualPercentageRate,
                    new DisclosureAmounts(l.AmountFinanced, l.FinanceCharge, l.TotalOfPayments))).ToList()))
            .OrderBy(d => d.LenderCode, StringComparer.Ordinal).ThenBy(d => d.AccountNumber, StringComparer.Ordinal).ThenBy(d => d.RepaymentDisclosureId)
            .ToList();
        var summary = disclosures
            .GroupBy(d => (d.LenderCode, d.LenderName, d.Reason))
            .Select(g => new DisclosuresMadeSummaryLine(g.Key.LenderCode, g.Key.LenderName, g.Key.Reason, g.Count(), g.Sum(d => d.Loans.Count),
                g.Count(d => d.Status == DisclosurePrintStatuses.Held), g.Aggregate(DisclosureAmounts.Zero, (sum, d) => sum + d.Amounts)))
            .OrderBy(s => s.LenderCode, StringComparer.Ordinal).ThenBy(s => Array.IndexOf(DisclosureReasons.All, s.Reason))
            .ToList();
        var lenderCode = lenderId is null ? null : await db.Lenders.Where(l => l.LenderId == lenderId).Select(l => l.LenderCode).SingleOrDefaultAsync(ct);
        return new DisclosuresMadeReport(day, lenderCode, summary, disclosures, await waiting.CountAsync(ct));
    }

    public static string ReasonName(string reason) => reason switch
    {
        DisclosureReasons.NewLoans => "New loans",
        DisclosureReasons.Terms => "Changed terms",
        DisclosureReasons.Request => "Staff request",
        _ => reason,
    };

    /// <summary>As printed on the disclosure.</summary>
    public static string Rate(decimal percent) => DisclosureRules.Rate(percent);

    /// <summary>As printed on the disclosure: to 3 decimal places.</summary>
    public static string Apr(decimal percent) => percent.ToString("0.000", CultureInfo.InvariantCulture) + "%";

    /// <summary>One row per loan on a disclosure.</summary>
    public static byte[] Csv(DisclosuresMadeReport report) => ReportCsv.Build(
        ["Disclosure date", "Lender", "Document ID", "Borrower account", "Borrower", "Billing group", "Reason", "Print status", "Held reason",
         "First payment", "Number of payments", "Disclosure APR", "Loan number", "Interest rate", "Principal", "Interest and fees",
         "Amount financed", "Finance charge", "Total of payments", "Loan APR"],
        report.Disclosures.SelectMany(d => d.Loans.Select(l => new[]
        {
            ReportCsv.Day(report.DisclosureDate), d.LenderCode, d.DocumentId, d.AccountNumber, d.BorrowerName,
            d.GroupNumber?.ToString(CultureInfo.InvariantCulture) ?? "", ReasonName(d.Reason), d.Status, d.HeldReason ?? "",
            d.FirstPaymentDate is { } first ? ReportCsv.Day(first) : "", d.NumberOfPayments?.ToString(CultureInfo.InvariantCulture) ?? "",
            Apr(d.AnnualPercentageRate), l.LoanNumber, Rate(l.InterestRate), ReportCsv.Amount(l.PrincipalBalance), ReportCsv.Amount(l.InterestAndFees),
            ReportCsv.Amount(l.Amounts.AmountFinanced), ReportCsv.Amount(l.Amounts.FinanceCharge), ReportCsv.Amount(l.Amounts.TotalOfPayments),
            Apr(l.AnnualPercentageRate),
        })));

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the disclosures made report"]);
    }
}
