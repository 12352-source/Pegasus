using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

public sealed record LoanTypeChoice(string LoanTypeCode, string LoanProgramName, int LenderId);

public sealed record DelinquentLoanLine(
    int LoanId, string LenderCode, string LoanNumber, string AccountNumber, string BorrowerName, string LoanTypeCode, string LoanTypeName,
    int DaysPastDue, DateOnly? DateOfFirstDelinquency, decimal AmountPastDue, decimal LateFeesOwed, decimal PrincipalBalance,
    decimal? ScheduledPayment, DateOnly NextPaymentDueDate, string PaymentMethod, DateOnly? DateLastPaid,
    DateOnly? LastContactDate, string? LastContactAction, string? LastContactOutcome, int PendingActions);

public sealed record AgingBucket(int Loans, decimal AmountPastDue, decimal PrincipalBalance)
{
    public static readonly AgingBucket Empty = new(0, 0, 0);
    public static AgingBucket operator +(AgingBucket a, AgingBucket b) => new(a.Loans + b.Loans, a.AmountPastDue + b.AmountPastDue, a.PrincipalBalance + b.PrincipalBalance);
}

/// <summary>One lender's loans in each age bucket (<see cref="DelinquentLoansReportService.BucketNames"/>).</summary>
public sealed record AgingLine(string LenderCode, string LenderName, IReadOnlyList<AgingBucket> Buckets)
{
    public AgingBucket Total => Buckets.Aggregate(AgingBucket.Empty, (sum, b) => sum + b);
}

public sealed record DelinquentLoansReport(
    DateTime AsOfLocal, string? LenderCode, string? LoanTypeCode, int MinimumDays, bool MostLateFirst,
    IReadOnlyList<AgingLine> Aging, IReadOnlyList<DelinquentLoanLine> Loans)
{
    public AgingLine AgingTotal => new("", "Total", Enumerable.Range(0, DelinquentLoansReportService.BucketNames.Length)
        .Select(i => Aging.Aggregate(AgingBucket.Empty, (sum, a) => sum + a.Buckets[i])).ToList());
}

/// <summary>
/// Reports › Delinquent loans (R-67, docs/09-reports.md): every active loan that is past due today, most late first,
/// with the borrower, loan type, payment information and the last delinquency contact. It reads each loan's
/// <c>DaysPastDue</c>, which the nightly delinquency job (Phase 7) keeps, so it is empty until that job runs.
/// </summary>
public class DelinquentLoansReportService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, BusinessClock business)
{
    public static readonly string[] BucketNames = ["1–29 days", "30–59 days", "60–89 days", "90–119 days", "120+ days"];

    /// <summary>The bucket a number of days past due falls in: 0 for 1–29 up to 4 for 120 and over.</summary>
    public static int BucketOf(int daysPastDue) => daysPastDue switch { < 30 => 0, < 60 => 1, < 90 => 2, < 120 => 3, _ => 4 };

    public async Task<bool> CanViewAsync(CancellationToken ct = default) =>
        (await permissions.GetForCurrentUserAsync(ct)).CanViewPage("Delinquency Actions");

    public async Task<List<LenderChoice>> LendersAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Lenders.AsNoTracking().OrderBy(l => l.LenderCode).Select(l => new LenderChoice(l.LenderId, l.LenderCode, l.LenderName)).ToListAsync(ct);
    }

    public async Task<List<LoanTypeChoice>> LoanTypesAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanPrograms.AsNoTracking().OrderBy(p => p.LoanTypeCode).Select(p => new LoanTypeChoice(p.LoanTypeCode, p.LoanProgramName, p.LenderId)).ToListAsync(ct);
    }

    /// <param name="lenderId">Nothing: every lender.</param>
    /// <param name="loanTypeCode">Nothing: every loan type.</param>
    /// <param name="minimumDays">At least this many days past due (1 or more).</param>
    public async Task<DelinquentLoansReport> GetAsync(int? lenderId, string? loanTypeCode, int minimumDays, bool mostLateFirst = true, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        minimumDays = Math.Max(1, minimumDays);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var query = db.Loans.AsNoTracking().Where(l => l.LoanStatus == LoanStatuses.Active && l.DaysPastDue >= minimumDays);
        if (lenderId is { } lender) query = query.Where(l => l.LenderId == lender);
        if (!string.IsNullOrEmpty(loanTypeCode)) query = query.Where(l => l.LoanTypeCode == loanTypeCode);

        var loans = await query.Select(l => new
        {
            l.LoanId, LenderCode = l.Lender.LenderCode, LenderName = l.Lender.LenderName, l.LoanNumber, l.LoanTypeCode, TypeName = l.Program.LoanProgramName,
            l.DaysPastDue, l.DateOfFirstDelinquency, l.AmountPastDue, l.LateFeeAssessed, l.LateFeePaid, l.LateFeeWaived, l.PrincipalBalance,
            Scheduled = l.CurrentPaymentTerm == null ? (decimal?)null : l.CurrentPaymentTerm.ExpectedPaymentAmount,
            l.NextPaymentDueDate, l.PaymentMethod, l.DateLastPaid,
        }).ToListAsync(ct);

        var ids = loans.Select(l => l.LoanId).ToList();
        var borrowers = (await db.LoanParties.AsNoTracking().Where(p => ids.Contains(p.LoanId) && p.Role == PartyRoles.Borrower)
                .Select(p => new { p.LoanId, p.Person.AccountNumber, p.Person.FirstName, p.Person.LastName }).ToListAsync(ct))
            .GroupBy(p => p.LoanId).ToDictionary(g => g.Key, g => g.First());

        // A late fee isn't a contact. What counts is a call, email or letter staff or the system finished.
        var actions = await db.LoanDelinquencyActions.AsNoTracking()
            .Where(a => ids.Contains(a.LoanId) && (a.Status == DelinquencyActionStatuses.Done || a.Status == DelinquencyActionStatuses.Pending))
            .Select(a => new { a.LoanId, a.LoanDelinquencyActionId, a.ActionCode, a.Status, a.Outcome, a.CompletedDate, a.TriggeredDate })
            .ToListAsync(ct);
        var lastContact = actions.Where(a => a.Status == DelinquencyActionStatuses.Done && a.ActionCode != DelinquencyActionCodes.LateFee)
            .GroupBy(a => a.LoanId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.CompletedDate ?? a.TriggeredDate).ThenByDescending(a => a.LoanDelinquencyActionId).First());
        var pending = actions.Where(a => a.Status == DelinquencyActionStatuses.Pending && a.ActionCode != DelinquencyActionCodes.LateFee)
            .GroupBy(a => a.LoanId).ToDictionary(g => g.Key, g => g.Count());

        var lines = loans.Select(l =>
        {
            var b = borrowers.GetValueOrDefault(l.LoanId);
            var c = lastContact.GetValueOrDefault(l.LoanId);
            return new DelinquentLoanLine(l.LoanId, l.LenderCode, l.LoanNumber, b?.AccountNumber ?? "", b is null ? "" : $"{b.FirstName} {b.LastName}", l.LoanTypeCode, l.TypeName,
                l.DaysPastDue, l.DateOfFirstDelinquency, l.AmountPastDue, l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived, l.PrincipalBalance, l.Scheduled, l.NextPaymentDueDate.Value,
                l.PaymentMethod, l.DateLastPaid, c is null ? null : c.CompletedDate ?? c.TriggeredDate, c?.ActionCode, c?.Outcome, pending.GetValueOrDefault(l.LoanId));
        });

        var ordered = (mostLateFirst
            ? lines.OrderByDescending(l => l.DaysPastDue).ThenByDescending(l => l.AmountPastDue)
            : lines.OrderBy(l => l.DaysPastDue).ThenByDescending(l => l.AmountPastDue))
            .ThenBy(l => l.BorrowerName, StringComparer.Ordinal).ThenBy(l => l.LoanNumber, StringComparer.Ordinal).ToList();

        var aging = loans.GroupBy(l => (l.LenderCode, l.LenderName))
            .Select(g => new AgingLine(g.Key.LenderCode, g.Key.LenderName, Enumerable.Range(0, BucketNames.Length).Select(i =>
            {
                var inBucket = g.Where(l => BucketOf(l.DaysPastDue) == i).ToList();
                return new AgingBucket(inBucket.Count, inBucket.Sum(l => l.AmountPastDue), inBucket.Sum(l => l.PrincipalBalance));
            }).ToList()))
            .OrderBy(a => a.LenderCode, StringComparer.Ordinal).ToList();

        var lenderCodeShown = lenderId is null ? null : await db.Lenders.Where(l => l.LenderId == lenderId).Select(l => l.LenderCode).SingleOrDefaultAsync(ct);
        return new DelinquentLoansReport(business.Now, lenderCodeShown, string.IsNullOrEmpty(loanTypeCode) ? null : loanTypeCode, minimumDays, mostLateFirst, aging, ordered);
    }

    public static string MethodName(string method) => method == PaymentMethods.Ach ? "ACH" : "Paper bill";

    public static string ActionName(string? action) => action switch
    {
        DelinquencyActionCodes.Call => "Call",
        DelinquencyActionCodes.Email => "Email",
        DelinquencyActionCodes.Letter => "Letter",
        _ => action ?? "",
    };

    /// <summary>"Call, contacted" for the screen and PDF; "None yet" when nobody has tried.</summary>
    public static string ContactText(DelinquentLoanLine l) => l.LastContactDate is null
        ? "None yet"
        : $"{l.LastContactDate:yyyy-MM-dd} {ActionName(l.LastContactAction)}" + (string.IsNullOrEmpty(l.LastContactOutcome) ? "" : $", {l.LastContactOutcome!.ToLowerInvariant().Replace('_', ' ')}");

    /// <summary>One row per loan.</summary>
    public static byte[] Csv(DelinquentLoansReport report) => ReportCsv.Build(
        ["Days past due", "Borrower account", "Borrower", "Loan number", "Lender", "Loan type", "Loan type name", "Date of first delinquency", "Amount past due",
         "Late fees owed", "Principal balance", "Scheduled payment", "Next payment due", "Payment method", "Date last paid",
         "Last contact date", "Last contact", "Last contact outcome", "Actions waiting"],
        report.Loans.Select(l => new[]
        {
            l.DaysPastDue.ToString(CultureInfo.InvariantCulture), l.AccountNumber, l.BorrowerName, l.LoanNumber, l.LenderCode, l.LoanTypeCode, l.LoanTypeName,
            l.DateOfFirstDelinquency is { } d ? ReportCsv.Day(d) : "", ReportCsv.Amount(l.AmountPastDue), ReportCsv.Amount(l.LateFeesOwed), ReportCsv.Amount(l.PrincipalBalance),
            l.ScheduledPayment is { } s ? ReportCsv.Amount(s) : "", ReportCsv.Day(l.NextPaymentDueDate), MethodName(l.PaymentMethod), l.DateLastPaid is { } p ? ReportCsv.Day(p) : "",
            l.LastContactDate is { } c ? ReportCsv.Day(c) : "", ActionName(l.LastContactAction), l.LastContactOutcome ?? "", l.PendingActions.ToString(CultureInfo.InvariantCulture),
        }));

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the delinquent loans report"]);
    }
}
