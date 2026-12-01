using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>A forgiveness posted by hand on the Payments page follows the program's method (R-117, decided 2026-12-01, option 2).</summary>
[Collection(DatabaseCollection.Name)]
public class ManualForgivenessTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static readonly DateOnly Today = D(11, 30);

    private sealed record Setup(string PayCode, int LoanId, byte[] RowVersion);

    /// <summary>A 0% program with the method, and one loan of original 1000.00 owing 400.00.</summary>
    private Task<Setup> SetUpAsync(string method) => fixture.AsUser(System, async (_, db) =>
    {
        var code = NewCode();
        var payCode = "M" + code[..8];
        var lender = new Lender { LenderCode = code, LenderName = "Manual forgiveness test" };
        var forgiveness = new PaymentApplicationCode { ApplicationCode = payCode, Description = "Forgiveness", ApplicationMethod = ApplicationMethods.Standard, AdvancesDueDate = false, IsForgiveness = true };
        var program = new LoanProgram
        {
            LoanTypeCode = code, LoanProgramName = "Manual forgiveness test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
            RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            ForgivenessMethod = method, ForgivenessPaymentCode = method == ForgivenessMethods.None ? null : payCode,
        };
        var loan = new Loan
        {
            LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "MF-" + NewCode(), Lender = lender, Program = program,
            LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15), OriginalPrincipalAmount = 1000m, PrincipalBalance = 400m,
            InterestStartDate = D(7, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 0m, NextPaymentDueDate = D(12, 1), PaymentDueDay = 1,
            DateLastPaid = D(10, 1), PartialPaymentAmount = 0m,
        };
        db.AddRange(lender, forgiveness, program, loan);
        await db.SaveChangesAsync();
        var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(12, 1) };
        db.Add(term);
        await db.SaveChangesAsync();
        loan.CurrentPaymentTermId = term.PaymentTermId;
        await db.SaveChangesAsync();
        return new Setup(payCode, loan.LoanId, loan.RowVersion);
    });

    private Task<int> PostAsync(Setup s, decimal amount, string? note = null) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(s.LoanId, s.RowVersion, amount, Today, PaymentSources.Other, s.PayCode, note));

    [Fact]
    public async Task A_program_with_no_forgiveness_refuses_a_manual_forgiveness()
    {
        // The forgiveness code exists (codes belong to no program), but the loan's program says it doesn't forgive.
        var s = await SetUpAsync(ForgivenessMethods.None);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => PostAsync(s, 50m));
        Assert.Contains("doesn't forgive", ex.Message);
    }

    [Fact]
    public async Task A_fixed_amount_forgiveness_can_not_be_more_than_the_balance()
    {
        var s = await SetUpAsync(ForgivenessMethods.Fixed);
        await Assert.ThrowsAsync<ValidationException>(() => PostAsync(s, 400.01m));
        await PostAsync(s, 400m);
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(0m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.LoanId)).PrincipalBalance);
            return 0;
        });
    }

    [Fact]
    public async Task A_percentage_forgiveness_is_never_more_than_the_original_amount()
    {
        var s = await SetUpAsync(ForgivenessMethods.Percent);
        await PostAsync(s, 250m); // 25% of the original 1000.00 and less than the 400.00 owed
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(150m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.LoanId)).PrincipalBalance);
            return 0;
        });
    }

    [Fact]
    public async Task A_service_obligation_forgiveness_by_hand_needs_a_reason_that_goes_on_the_timeline()
    {
        var s = await SetUpAsync(ForgivenessMethods.Service);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => PostAsync(s, 100m));
        Assert.Contains("Say why", ex.Message);

        await PostAsync(s, 100m, "Twelve months verified 11/14");
        await fixture.AsUser(System, async (_, db) =>
        {
            var e = await db.LoanEvents.AsNoTracking().SingleAsync(x => x.LoanId == s.LoanId && x.EventType == LoanEventTypes.Forgiven);
            Assert.Contains("Twelve months verified 11/14", e.Details);
            return 0;
        });
    }
}
