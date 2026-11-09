using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public sealed record BillAmounts(decimal PastDue, decimal CurrentDue, decimal LateFees, decimal TotalDue)
{
    public static readonly BillAmounts Zero = new(0, 0, 0, 0);
    public static BillAmounts operator +(BillAmounts a, BillAmounts b) =>
        new(a.PastDue + b.PastDue, a.CurrentDue + b.CurrentDue, a.LateFees + b.LateFees, a.TotalDue + b.TotalDue);
}

public sealed record BillMadeLoan(int LoanId, string LoanNumber, decimal Installment, BillAmounts Amounts);

public sealed record BillMadeLine(
    int BillingStatementId, string LenderCode, string LenderName, string AccountNumber, string BorrowerName, int? BillingGroupId, byte? GroupNumber, string BillType,
    DateOnly DueDate, string PrintStatus, string? HeldReason, int? ReplacesBillingStatementId, BillAmounts Amounts, IReadOnlyList<BillMadeLoan> Loans);

/// <summary>One lender and bill type's bills for the day.</summary>
public sealed record BillsMadeSummaryLine(string LenderCode, string LenderName, string BillType, int Bills, int Loans, int Held, BillAmounts Amounts);

public sealed record BillsMadeReport(DateOnly BilledDate, string? LenderCode, IReadOnlyList<BillsMadeSummaryLine> Summary, IReadOnlyList<BillMadeLine> Bills)
{
    public BillsMadeSummaryLine Total => new("", "Total", "", Summary.Sum(s => s.Bills), Summary.Sum(s => s.Loans), Summary.Sum(s => s.Held),
        Summary.Aggregate(BillAmounts.Zero, (sum, s) => sum + s.Amounts));
}

/// <summary>
/// Reports › Bills Made (R-56, docs/09-reports.md): the bills made on one billed date, by the nightly run or re-made by staff,
/// for every lender or one. Open to anyone who can see the Billing Statements page.
/// </summary>
public class BillsMadeReportService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanViewPage(FieldCatalog.BillingStatementsPage);

    public async Task<List<LenderChoice>> LendersAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode).Select(l => new LenderChoice(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    /// <summary>The most recent day bills were made, the page's starting day. Nothing if no bill has been made yet.</summary>
    public async Task<DateOnly?> LatestBilledDateAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BillingStatements.MaxAsync(b => (DateOnly?)b.BilledDate, ct);
    }

    /// <param name="lenderId">Nothing: every lender.</param>
    public async Task<BillsMadeReport> GetAsync(DateOnly billedDate, int? lenderId, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.BillingStatements.AsNoTracking().Where(b => b.BilledDate == billedDate);
        if (lenderId is { } id) query = query.Where(b => b.LenderId == id);
        var rows = await query
            .Select(b => new
            {
                b.BillingStatementId, b.Lender.LenderCode, b.Lender.LenderName, b.Person.AccountNumber, Name = b.Person.FirstName + " " + b.Person.LastName,
                b.BillingGroupId, GroupNumber = b.BillingGroup == null ? (byte?)null : b.BillingGroup.GroupNumber, b.BillType, b.DueDate, b.PrintStatus, b.HeldReason, b.ReplacesBillingStatementId,
                b.AmountPastDue, b.CurrentDue, b.LateFeesDue, b.TotalDue,
                Loans = b.Loans.OrderBy(l => l.Sequence).Select(l => new
                {
                    l.LoanId, l.Loan.LoanNumber, l.Installment, l.AmountPastDue, l.CurrentDue, l.LateFeesDue, l.TotalDue,
                }).ToList(),
            })
            .ToListAsync(ct);

        var bills = rows
            .Select(b => new BillMadeLine(b.BillingStatementId, b.LenderCode, b.LenderName, b.AccountNumber, b.Name, b.BillingGroupId, b.GroupNumber, b.BillType,
                b.DueDate, b.PrintStatus, b.HeldReason, b.ReplacesBillingStatementId, new BillAmounts(b.AmountPastDue, b.CurrentDue, b.LateFeesDue, b.TotalDue),
                b.Loans.Select(l => new BillMadeLoan(l.LoanId, l.LoanNumber, l.Installment, new BillAmounts(l.AmountPastDue, l.CurrentDue, l.LateFeesDue, l.TotalDue))).ToList()))
            .OrderBy(b => b.LenderCode, StringComparer.Ordinal).ThenBy(b => b.AccountNumber, StringComparer.Ordinal).ThenBy(b => b.BillingStatementId)
            .ToList();
        var summary = bills
            .GroupBy(b => (b.LenderCode, b.LenderName, b.BillType))
            .Select(g => new BillsMadeSummaryLine(g.Key.LenderCode, g.Key.LenderName, g.Key.BillType, g.Count(), g.Sum(b => b.Loans.Count),
                g.Count(b => b.PrintStatus == BillPrintStatuses.Held), g.Aggregate(BillAmounts.Zero, (sum, b) => sum + b.Amounts)))
            .OrderBy(s => s.LenderCode, StringComparer.Ordinal).ThenBy(s => s.BillType == BillTypes.Ach ? 0 : 1)
            .ToList();
        var lenderCode = lenderId is null ? null : await db.Lenders.Where(l => l.LenderId == lenderId).Select(l => l.LenderCode).SingleOrDefaultAsync(ct);
        return new BillsMadeReport(billedDate, lenderCode, summary, bills);
    }

    public static string TypeName(string billType) => billType == BillTypes.Ach ? "ACH" : "Paper";

    /// <summary>One row per loan on a bill.</summary>
    public static byte[] Csv(BillsMadeReport report) => ReportCsv.Build(
        ["Billed date", "Lender", "Bill", "Borrower account", "Borrower", "Billing group", "Type", "Due date", "Print status", "Held reason",
         "Replaces bill", "Loan number", "Installment", "Past due", "Current due", "Late fees", "Total due"],
        report.Bills.SelectMany(b => b.Loans.Select(l => new[]
        {
            ReportCsv.Day(report.BilledDate), b.LenderCode, b.BillingStatementId.ToString(CultureInfo.InvariantCulture), b.AccountNumber, b.BorrowerName,
            b.GroupNumber?.ToString(CultureInfo.InvariantCulture) ?? "", TypeName(b.BillType), ReportCsv.Day(b.DueDate), b.PrintStatus, b.HeldReason ?? "",
            b.ReplacesBillingStatementId?.ToString(CultureInfo.InvariantCulture) ?? "", l.LoanNumber, ReportCsv.Amount(l.Installment), ReportCsv.Amount(l.Amounts.PastDue),
            ReportCsv.Amount(l.Amounts.CurrentDue), ReportCsv.Amount(l.Amounts.LateFees), ReportCsv.Amount(l.Amounts.TotalDue),
        })));

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the bills made report"]);
    }
}
