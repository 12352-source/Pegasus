using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// A fixed-rate loan at 0% interest, from the loan load to the payoff (2026-11-16). The program allows 0%
/// ("Zero rate allowed"). $1,000 from 2026-10-01, ten $100 payments, first due Nov 1. The pieces are tested alone
/// elsewhere (schedule, APR, the load check); this follows one loan through all of them.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class ZeroRateLoanTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private async Task<(int LoanId, LoanLoadResponse Result)> LoadZeroRateLoanAsync()
    {
        string lenderCode = NewCode(), typeCode = NewCode(), ssn = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(), sourceId = "ZER-" + NewCode();
        var templateCode = "BILL" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>().UploadAsync(templateCode, "Test bill", "bill.pdf", BillingTests.SampleTemplate()));
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender
            {
                LenderCode = lenderCode, LenderName = "Zero rate test", BorrowerCallCenterPhone = "+15125550100", Website = "https://www.example.org",
                BillReferenceCode = "LOCKBOX 1", BillTemplateCode = templateCode, PaymentAddressLine1 = "PO Box 1", PaymentCity = "Austin",
                PaymentStateProvince = "TX", PaymentPostalCode = "78711",
            };
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = typeCode, LoanProgramName = "Zero rate test", Lender = lender, MinimumPaymentAmount = 10m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true,
                DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            });
            await db.SaveChangesAsync();
        });
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Zero " + NewCode(), "ZER"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "ZER",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode, LoanTypeCode = typeCode, LoanOpenDate = D(10, 1),
                        OriginalPrincipalAmount = 1000m, PrincipalBalance = 1000m, InterestStartDate = D(10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = 100m, NumberOfPayments = 10 },
                        Borrower = new()
                        {
                            FirstName = "Zed", LastName = "Zero" + NewCode()[..5], DateOfBirth = new(1998, 3, 4), Ssn = ssn,
                            Addresses = [new() { Line1 = "1 Zero St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        var loanId = await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync());
        return (loanId, result);
    }

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private async Task<Payment> PostAsync(int loanId, decimal amount, DateOnly effective)
    {
        var loan = await GetLoanAsync(loanId);
        var id = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, effective, PaymentSources.Check));
        return await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == id));
    }

    [Fact]
    public async Task A_fixed_zero_percent_loan_loads_accrues_nothing_bills_and_pays_down_principal_only()
    {
        // 1. Loads at 0% with ten $100 payments, which pay it off exactly: nothing to warn about.
        var (loanId, result) = await LoadZeroRateLoanAsync();
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        Assert.Empty(result.Results[0].Warnings);
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((RateTypes.Fixed, 0m, 1000m, LoanStatuses.Active, D(11, 1)),
            (loan.RateType, loan.CurrentInterestRate, loan.PrincipalBalance, loan.LoanStatus, loan.NextPaymentDueDate));
        var term = await fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().SingleAsync(t => t.LoanId == loanId));
        Assert.Equal((100m, 10), (term.ExpectedPaymentAmount, term.NumberOfPayments));
        Assert.True(term.AnnualPercentageRate is null or 0m, $"APR was {term.AnnualPercentageRate}");

        // 2. A month of the nightly interest job: no interest, whether or not it writes zero-dollar day rows.
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AccrualService>().RunAsync(D(10, 31), dryRun: false));
        loan = await GetLoanAsync(loanId);
        Assert.Equal((0m, 1000m), (loan.InterestAccrued, loan.PrincipalBalance));
        var days = await fixture.AsUser(System, (_, db) => db.LoanDailyInterest.AsNoTracking().Where(i => i.LoanId == loanId).ToListAsync());
        Assert.All(days, d => Assert.Equal(0m, d.InterestAmount));

        // 3. The monthly bill is the $100 payment, at a 0% rate.
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RunAsync(D(10, 11), dryRun: false));
        var bill = await fixture.AsUser(System, (_, db) => db.BillingStatements.AsNoTracking().Include(b => b.Loans)
            .SingleAsync(b => b.Loans.Any(l => l.LoanId == loanId)));
        Assert.Equal((D(11, 1), 0m, 100m, 100m), (bill.DueDate, bill.AmountPastDue, bill.CurrentDue, bill.TotalDue));
        var row = Assert.Single(bill.Loans);
        Assert.Equal((100m, 1000m, 0m), (row.Installment, row.PrincipalBalance, row.InterestRate));

        // 4. A payment is all principal and moves the due date a month.
        var first = await PostAsync(loanId, 100m, D(11, 1));
        Assert.Equal((0m, 0m, 100m, 1, D(12, 1)), (first.InterestAmount, first.LateFeeAmount, first.PrincipalAmount, first.MonthsAdvanced, first.DueDateAfter));
        loan = await GetLoanAsync(loanId);
        Assert.Equal((900m, 0m, 0m), (loan.PrincipalBalance, loan.InterestAccrued, loan.InterestPaid));

        // 5. The payoff is the principal, even weeks later, and paying exactly that clears the loan.
        Assert.Equal(900m, await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PayoffAsync(loanId, D(11, 16))));
        var payoff = await PostAsync(loanId, 900m, D(11, 16));
        Assert.Equal((0m, 900m), (payoff.InterestAmount, payoff.PrincipalAmount));
        Assert.Equal(0m, (await GetLoanAsync(loanId)).PrincipalBalance);
    }
}
