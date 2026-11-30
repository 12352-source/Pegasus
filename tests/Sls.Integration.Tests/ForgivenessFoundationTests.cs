using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reference;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The small foundations of forgiveness (R-117, R-120, R-122; docs/02 "Forgiveness methods"): the payment code flag and the program settings.</summary>
[Collection(DatabaseCollection.Name)]
public class ForgivenessFoundationTests(DatabaseFixture fixture)
{
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private Task SaveCodeAsync(PaymentApplicationCode code, bool isNew) => fixture.AsUser(AppUser.SystemUserId, async (sp, db) =>
    {
        if (!isNew) code.RowVersion = (await db.PaymentApplicationCodes.AsNoTracking().SingleAsync(c => c.ApplicationCode == code.ApplicationCode)).RowVersion;
        await sp.GetRequiredService<PaymentCodeService>().SaveAsync(code, isNew);
        return 0;
    });

    [Fact]
    public async Task A_forgiveness_code_is_applied_the_standard_way()
    {
        var wrong = new PaymentApplicationCode { ApplicationCode = NewCode(), Description = "Forgive", ApplicationMethod = ApplicationMethods.PrincipalOnly, IsForgiveness = true, AdvancesDueDate = false };
        var ex = await Assert.ThrowsAsync<ValidationException>(() => SaveCodeAsync(wrong, isNew: true));
        Assert.Contains("standard way", ex.Message);

        var code = NewCode();
        await SaveCodeAsync(new PaymentApplicationCode { ApplicationCode = code, Description = "Forgive", ApplicationMethod = ApplicationMethods.Standard, IsForgiveness = true, AdvancesDueDate = false }, isNew: true);
        await fixture.AsUser(AppUser.SystemUserId, async (sp, db) =>
        {
            Assert.True((await db.PaymentApplicationCodes.FindAsync(code))!.IsForgiveness);
            return 0;
        });
    }

    [Fact]
    public async Task A_forgiveness_code_does_not_move_the_due_date()
    {
        var moves = new PaymentApplicationCode { ApplicationCode = NewCode(), Description = "Forgive", ApplicationMethod = ApplicationMethods.Standard, IsForgiveness = true, AdvancesDueDate = true };
        var ex = await Assert.ThrowsAsync<ValidationException>(() => SaveCodeAsync(moves, isNew: true));
        Assert.Contains("doesn't move the due date", ex.Message);
    }

    [Fact]
    public async Task Whether_a_code_is_a_forgiveness_cannot_change_once_payments_use_it()
    {
        var code = NewCode();
        await SaveCodeAsync(new PaymentApplicationCode { ApplicationCode = code, Description = "Ordinary", ApplicationMethod = ApplicationMethods.Standard }, isNew: true);

        // Before it's used, the flag can be changed.
        await SaveCodeAsync(new PaymentApplicationCode { ApplicationCode = code, Description = "Ordinary", ApplicationMethod = ApplicationMethods.Standard, IsForgiveness = true, AdvancesDueDate = false }, isNew: false);
        await SaveCodeAsync(new PaymentApplicationCode { ApplicationCode = code, Description = "Ordinary", ApplicationMethod = ApplicationMethods.Standard, IsForgiveness = false }, isNew: false);

        // A payment using it locks the flag.
        await fixture.AsUser(AppUser.SystemUserId, async (sp, db) =>
        {
            var lenderCode = NewCode();
            var lender = new Lender { LenderCode = lenderCode, LenderName = "Forgiveness test" };
            var program = new LoanProgram
            {
                LoanTypeCode = lenderCode, LoanProgramName = "Forgiveness test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "FRG-" + lenderCode, Lender = lender, Program = program,
                LoanStatus = LoanStatuses.Active, LoanStatusDate = new DateOnly(2026, 6, 15), LoanOpenDate = new DateOnly(2026, 6, 15), OriginalPrincipalAmount = 1000m,
                PrincipalBalance = 1000m, InterestStartDate = new DateOnly(2026, 7, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 0m,
                NextPaymentDueDate = new DateOnly(2026, 8, 1), PaymentDueDay = 1,
            };
            db.AddRange(lender, program, loan);
            await db.SaveChangesAsync();
            db.Payments.Add(new Payment { LoanId = loan.LoanId, ApplicationCode = code, PrincipalAmount = 1m, EffectiveDate = new DateOnly(2026, 11, 1), ProcessedDate = new DateOnly(2026, 11, 1) });
            await db.SaveChangesAsync();
            return 0;
        });
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            SaveCodeAsync(new PaymentApplicationCode { ApplicationCode = code, Description = "Ordinary", ApplicationMethod = ApplicationMethods.Standard, IsForgiveness = true, AdvancesDueDate = false }, isNew: false));
        Assert.Contains("can't be changed", ex.Message);
    }

    [Fact]
    public void An_academic_period_is_read_and_shown_as_a_month_and_year()
    {
        Assert.True(AcademicPeriods.TryParse("2025-09", out var month));
        Assert.Equal(new DateOnly(2025, 9, 1), month);
        Assert.Equal("Sep 2025", AcademicPeriods.Show(month));
        Assert.Equal("Sep 2025 – May 2026", AcademicPeriods.Show(month, new DateOnly(2026, 5, 1)));
        Assert.Equal("2025-09", AcademicPeriods.Text(month));
        foreach (var bad in new[] { "", "2025-9", "2025/09", "2025-13", "2025-00", "1800-01", "Sep 2025", "2025-09-01" })
            Assert.False(AcademicPeriods.TryParse(bad, out _), bad);
    }
}
