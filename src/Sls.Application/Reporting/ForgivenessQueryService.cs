using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sls.Application.Security;
using Sls.Application.Editing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Reporting;

/// <summary>What to look for (R-121). Anything left empty is not filtered on. Rates are annual percents (5.125 = 5.125%).</summary>
/// <param name="PeriodFrom">With <paramref name="PeriodTo"/>: loans whose academic period lies within these months (first of each month). A loan with no period is left out when either is set.</param>
public sealed record ForgivenessQueryFilter(
    string? LoanTypeCode = null, string? LoanStatus = null, decimal? RateFrom = null, decimal? RateTo = null,
    decimal? BalanceFrom = null, decimal? BalanceTo = null, DateOnly? PeriodFrom = null, DateOnly? PeriodTo = null)
{
    /// <summary>The problem with the filter as typed, or null when it is fine.</summary>
    public string? Problem =>
        RateFrom < 0 || RateTo < 0 ? "An interest rate can't be negative."
        : RateFrom > RateTo ? "The lowest interest rate is higher than the highest."
        : BalanceFrom < 0 || BalanceTo < 0 ? "A balance can't be negative."
        : BalanceFrom > BalanceTo ? "The lowest balance is higher than the highest."
        : PeriodFrom > PeriodTo ? "The academic period starts after it ends."
        : LoanStatus is { Length: > 0 } s && !LoanStatuses.All.Contains(s) ? "Choose a status from the list."
        : null;
}

/// <summary>
/// One loan in the query. <see cref="CurrentBalance"/> is what is owed as the system last worked it out (the nightly interest job): the principal balance, plus
/// unpaid interest (never below 0), plus late and other fees owed. It is what a forgiveness is capped at (R-118, R-119).
/// </summary>
public sealed record ForgivenessQueryRow(
    int LoanId, string LoanNumber, string? BorrowerName, string? BorrowerAccountNumber, string LenderCode, string LoanTypeCode, string LoanStatus,
    decimal InterestRate, DateOnly? PeriodStart, DateOnly? PeriodEnd, decimal OriginalPrincipalAmount, decimal PrincipalBalance, decimal InterestOwed,
    decimal FeesOwed, decimal CurrentBalance);

/// <summary>The loans that matched, and the total of their current balances.</summary>
public sealed record ForgivenessQueryResult(IReadOnlyList<ForgivenessQueryRow> Rows)
{
    public decimal TotalCurrentBalance => Rows.Sum(r => r.CurrentBalance);
}

/// <summary>
/// The Forgiveness Query page (R-121, docs/02 "Forgiveness methods, the query, batches and reversal"): a list of loans to look at when deciding whom to
/// forgive, filtered by loan type, status, interest rate, current balance and academic period, which can be exported to CSV. It changes nothing.
/// Saving the list as a batch comes in a later slice.
/// </summary>
public class ForgivenessQueryService(IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions)
{
    /// <summary>The fields a person must be able to see to use the page: the loan's number, status, type, rate and balance, and the borrower's name.</summary>
    public static bool CanView(PermissionSet p) =>
        new[] { nameof(Loan.LoanNumber), nameof(Loan.LoanStatus), nameof(Loan.LoanTypeCode), nameof(Loan.CurrentInterestRate), nameof(Loan.PrincipalBalance) }
            .All(f => p.CanView(nameof(Loan), f))
        && p.CanView(nameof(Person), nameof(Person.FirstName)) && p.CanView(nameof(Person), nameof(Person.LastName));

    public async Task<bool> CanViewAsync(CancellationToken ct = default) => CanView(await permissions.GetForCurrentUserAsync(ct));

    public async Task<List<LoanTypeChoice>> LoanTypesAsync(CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanPrograms.AsNoTracking().OrderBy(p => p.LoanTypeCode).Select(p => new LoanTypeChoice(p.LoanTypeCode, p.LoanProgramName, p.LenderId)).ToListAsync(ct);
    }

    public async Task<ForgivenessQueryResult> GetAsync(ForgivenessQueryFilter filter, CancellationToken ct = default)
    {
        await RequireViewAsync(ct);
        if (filter.Problem is { } problem) throw new ValidationException(problem);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var query = db.Loans.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(filter.LoanTypeCode)) query = query.Where(l => l.LoanTypeCode == filter.LoanTypeCode);
        if (!string.IsNullOrEmpty(filter.LoanStatus)) query = query.Where(l => l.LoanStatus == filter.LoanStatus);
        if (filter.RateFrom is { } rateFrom) query = query.Where(l => l.CurrentInterestRate >= rateFrom);
        if (filter.RateTo is { } rateTo) query = query.Where(l => l.CurrentInterestRate <= rateTo);
        // Within the months asked for: the period starts on or after the first and ends on or before the last (a period with no end counts as ending when it starts).
        if (filter.PeriodFrom is { } from) query = query.Where(l => l.AcademicPeriodStart != null && l.AcademicPeriodStart >= from);
        if (filter.PeriodTo is { } to) query = query.Where(l => l.AcademicPeriodStart != null && (l.AcademicPeriodEnd ?? l.AcademicPeriodStart) <= to);

        var rows = await query.OrderBy(l => l.LoanNumber).Select(l => new
        {
            l.LoanId, l.LoanNumber, LenderCode = l.Lender.LenderCode, l.LoanTypeCode, l.LoanStatus, l.CurrentInterestRate, l.AcademicPeriodStart, l.AcademicPeriodEnd,
            l.OriginalPrincipalAmount, l.PrincipalBalance, l.InterestAccrued,
            Fees = l.LateFeeAssessed - l.LateFeePaid - l.LateFeeWaived
                + l.ReturnedFeeAssessed - l.ReturnedFeePaid - l.ReturnedFeeWaived + l.SkipTraceFeeAssessed - l.SkipTraceFeePaid - l.SkipTraceFeeWaived,
            Borrower = l.Parties.Where(p => p.Role == PartyRoles.Borrower).Select(p => new { p.Person.FirstName, p.Person.LastName, p.Person.AccountNumber }).FirstOrDefault(),
        }).ToListAsync(ct);

        // The balance is worked out the way the Loans page shows it (interest to the cent, never below 0), so it is filtered here rather than in SQL.
        var result = rows.Select(l =>
        {
            var (interest, total) = CurrentBalanceOf(l.PrincipalBalance, l.InterestAccrued, l.Fees);
            return new ForgivenessQueryRow(l.LoanId, l.LoanNumber, l.Borrower is null ? null : $"{l.Borrower.FirstName} {l.Borrower.LastName}", l.Borrower?.AccountNumber,
                l.LenderCode, l.LoanTypeCode, l.LoanStatus, l.CurrentInterestRate, l.AcademicPeriodStart, l.AcademicPeriodEnd, l.OriginalPrincipalAmount, l.PrincipalBalance,
                interest, l.Fees, total);
        })
        .Where(r => (filter.BalanceFrom is not { } low || r.CurrentBalance >= low) && (filter.BalanceTo is not { } high || r.CurrentBalance <= high))
        .ToList();
        return new ForgivenessQueryResult(result);
    }

    /// <summary>The loan's unpaid interest to the cent (never below 0) and its current balance: principal + that interest + the fees owed.</summary>
    public static (decimal Interest, decimal Total) CurrentBalanceOf(decimal principalBalance, decimal interestAccrued, decimal feesOwed)
    {
        var interest = Math.Max(0m, InterestMath.ToCents(interestAccrued));
        return (interest, principalBalance + interest + feesOwed);
    }

    public static byte[] Csv(ForgivenessQueryResult result) => ReportCsv.Build(
        ["Loan number", "Borrower", "Borrower account", "Lender", "Loan type", "Status", "Interest rate", "Academic period start", "Academic period end",
         "Original amount", "Principal balance", "Interest owed", "Fees owed", "Current balance"],
        result.Rows.Select(r => new[]
        {
            r.LoanNumber, r.BorrowerName ?? "", r.BorrowerAccountNumber ?? "", r.LenderCode, r.LoanTypeCode, r.LoanStatus,
            r.InterestRate.ToString("0.######", CultureInfo.InvariantCulture), AcademicPeriods.Text(r.PeriodStart), AcademicPeriods.Text(r.PeriodEnd),
            ReportCsv.Amount(r.OriginalPrincipalAmount), ReportCsv.Amount(r.PrincipalBalance), ReportCsv.Amount(r.InterestOwed), ReportCsv.Amount(r.FeesOwed),
            ReportCsv.Amount(r.CurrentBalance),
        }));

    private async Task RequireViewAsync(CancellationToken ct)
    {
        if (!await CanViewAsync(ct)) throw new FieldPermissionException(["view the forgiveness query"]);
    }
}
