using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The Forgiveness Query (R-121): its filters, its current balance, the CSV, and who may use it.</summary>
[Collection(DatabaseCollection.Name)]
public class ForgivenessQueryTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static DateOnly M(int year, int month) => new(year, month, 1);

    /// <summary>Three loans of one new program: A (0%, 1000.00, Sep 2025 – May 2026), B (2.5%, 400.00 + 1.23 interest + 10.00 late fee, Jan – May 2026) and C (0%, paid off, no period).</summary>
    private async Task<(string Type, string A, string B, string C)> SetUpAsync()
    {
        var code = NewCode();
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Forgiveness query test" };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Forgiveness query test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            Loan NewLoan(string status, decimal rate, decimal original, decimal principal) => new()
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "FQ-" + NewCode(), Lender = lender, Program = program,
                LoanStatus = status, LoanStatusDate = new DateOnly(2026, 6, 15), LoanOpenDate = new DateOnly(2026, 6, 15), OriginalPrincipalAmount = original,
                PrincipalBalance = principal, InterestStartDate = new DateOnly(2026, 7, 1), RateType = RateTypes.Fixed, CurrentInterestRate = rate,
                NextPaymentDueDate = new DateOnly(2026, 8, 1), PaymentDueDay = 1,
            };
            var a = NewLoan(LoanStatuses.Active, 0m, 1000m, 1000m);
            (a.AcademicPeriodStart, a.AcademicPeriodEnd) = (M(2025, 9), M(2026, 5));
            var b = NewLoan(LoanStatuses.Active, 2.5m, 500m, 400m);
            (b.AcademicPeriodStart, b.AcademicPeriodEnd) = (M(2026, 1), M(2026, 5));
            (b.InterestAccrued, b.LateFeeAssessed) = (1.234m, 10m);
            var c = NewLoan(LoanStatuses.PaidOff, 0m, 300m, 0m);
            db.AddRange(lender, program, a, b, c);
            await db.SaveChangesAsync();
            return (code, a.LoanNumber, b.LoanNumber, c.LoanNumber);
        });
    }

    private Task<ForgivenessQueryResult> RunAsync(ForgivenessQueryFilter filter, int user = System) =>
        fixture.AsUser(user, (sp, _) => sp.GetRequiredService<ForgivenessQueryService>().GetAsync(filter));

    private static string[] Numbers(ForgivenessQueryResult r) => r.Rows.Select(x => x.LoanNumber).Order().ToArray();

    [Fact]
    public async Task The_filters_narrow_by_status_rate_balance_and_academic_period()
    {
        var (type, a, b, c) = await SetUpAsync();
        string[] Sorted(params string[] numbers) => numbers.Order().ToArray();

        Assert.Equal(Sorted(a, b, c), Numbers(await RunAsync(new(LoanTypeCode: type))));
        Assert.Equal(Sorted(a, b), Numbers(await RunAsync(new(type, LoanStatuses.Active))));
        Assert.Equal(Sorted(a, c), Numbers(await RunAsync(new(type, RateFrom: 0m, RateTo: 0m))));
        Assert.Equal(Sorted(b), Numbers(await RunAsync(new(type, RateFrom: 1m))));

        // Current balance = principal + unpaid interest to the cent + fees owed: B is 400.00 + 1.23 + 10.00.
        var result = await RunAsync(new(type, BalanceFrom: 400m, BalanceTo: 500m));
        var only = Assert.Single(result.Rows);
        Assert.Equal((b, 411.23m, 1.23m, 10m), (only.LoanNumber, only.CurrentBalance, only.InterestOwed, only.FeesOwed));
        Assert.Equal(Sorted(a), Numbers(await RunAsync(new(type, BalanceFrom: 500m))));
        Assert.Equal(Sorted(c), Numbers(await RunAsync(new(type, BalanceTo: 0m))));

        // Academic period: within the months asked for; a loan with none is left out once either month is given.
        Assert.Equal(Sorted(a, b), Numbers(await RunAsync(new(type, PeriodFrom: M(2025, 9), PeriodTo: M(2026, 5)))));
        Assert.Equal(Sorted(b), Numbers(await RunAsync(new(type, PeriodFrom: M(2026, 1), PeriodTo: M(2026, 5)))));
        Assert.Equal(Sorted(a, b), Numbers(await RunAsync(new(type, PeriodTo: M(2026, 5)))));
        Assert.Empty((await RunAsync(new(type, PeriodFrom: M(2027, 1)))).Rows);
        Assert.Equal(1000m + 411.23m, (await RunAsync(new(type, LoanStatus: LoanStatuses.Active))).TotalCurrentBalance);
    }

    [Fact]
    public async Task A_filter_that_makes_no_sense_is_refused()
    {
        var (type, _, _, _) = await SetUpAsync();
        foreach (var bad in new ForgivenessQueryFilter[]
                 {
                     new(type, RateFrom: 5m, RateTo: 1m), new(type, BalanceFrom: 10m, BalanceTo: 5m), new(type, PeriodFrom: M(2026, 5), PeriodTo: M(2026, 1)),
                     new(type, BalanceFrom: -1m), new(type, LoanStatus: "NOPE"),
                 })
            await Assert.ThrowsAsync<ValidationException>(() => RunAsync(bad));
    }

    [Fact]
    public async Task The_CSV_has_a_row_for_each_loan_and_no_secrets()
    {
        var (type, a, b, _) = await SetUpAsync();
        var csv = Encoding.UTF8.GetString(ForgivenessQueryService.Csv(await RunAsync(new(type, LoanStatuses.Active))));
        var lines = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Loan number,Borrower,Borrower account,Lender,Loan type,Status,Interest rate,Academic period start,Academic period end,", lines[0]);
        Assert.Contains(lines, l => l.StartsWith(a + ",") && l.Contains("2025-09,2026-05") && l.EndsWith(",1000.00"));
        Assert.Contains(lines, l => l.StartsWith(b + ",") && l.Contains(",2.5,") && l.EndsWith(",411.23"));
        Assert.DoesNotContain("Ssn", csv, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Only_someone_who_can_see_the_loan_and_borrower_fields_may_use_it()
    {
        var (type, _, _, _) = await SetUpAsync();
        var nobody = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"fq-{Guid.NewGuid():N}@example.test", DisplayName = "No access" };
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
        await Assert.ThrowsAsync<FieldPermissionException>(() => RunAsync(new(type), nobody));
        Assert.False(await fixture.AsUser(nobody, (sp, _) => sp.GetRequiredService<ForgivenessQueryService>().CanViewAsync()));
    }
}
