using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The test loan: $10,000 at 3.65% fixed, interest from 2026-07-01, so exactly $1.00 of interest a day
/// (2026 has 365 days). First payment due 2026-08-01, scheduled $100, on-time 90%.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class PaymentAndInterestTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private async Task<int> CreateLoanAsync(string rateType = RateTypes.Fixed, Guid? scheduleId = null, decimal achDiscount = 0m)
    {
        var code = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Interest test" };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Interest test", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = rateType, FixedInterestRate = rateType == RateTypes.Fixed ? 3.65m : null,
                VariableRateScheduleId = scheduleId, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "INT-" + code,
                Lender = lender, Program = program, LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15),
                OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m, InterestStartDate = D(7, 1), RateType = rateType,
                CurrentInterestRate = 3.65m - achDiscount, AchRateDiscountApplied = achDiscount, VariableRateScheduleId = scheduleId,
                NextPaymentDueDate = D(8, 1), PaymentDueDay = 1,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(8, 1) };
            db.AddRange(lender, program, loan, term);
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return loan.LoanId;
        });
    }

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task<List<Payment>> PaymentsAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).OrderBy(p => p.PaymentId).ToListAsync());

    private Task<AccrualSummary> AccrueAsync(DateOnly asOf) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AccrualService>().RunAsync(asOf, dryRun: false));

    private async Task<int> PostAsync(int loanId, decimal amount, DateOnly effective, int user = System)
    {
        var loan = await GetLoanAsync(loanId);
        return await fixture.AsUser(user, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, effective, PaymentSources.Check));
    }

    private async Task ReverseAsync(int paymentId, int user = System)
    {
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId));
        await fixture.AsUser(user, async (sp, _) => { await sp.GetRequiredService<PaymentService>().ReverseAsync(paymentId, payment.RowVersion); return 0; });
    }

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var login = $"pay-{Guid.NewGuid():N}@example.test";
        var user = new AppUser { AdLogin = login, DisplayName = login };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    [Fact]
    public async Task The_nightly_run_charges_each_day_once_and_catches_up()
    {
        var loanId = await CreateLoanAsync();

        var first = await AccrueAsync(D(7, 10));
        Assert.Contains(first.Loans, l => l.Interest == 10m);
        Assert.Equal((10m, D(7, 10)), ((await GetLoanAsync(loanId)).InterestAccrued, (await GetLoanAsync(loanId)).LastAccrualDate));

        await AccrueAsync(D(7, 10)); // a rerun adds nothing
        await AccrueAsync(D(7, 12)); // a missed night is caught up
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((12m, D(7, 12)), (loan.InterestAccrued, loan.LastAccrualDate));

        var days = await fixture.AsUser(System, (_, db) => db.LoanDailyInterest.AsNoTracking().Where(d => d.LoanId == loanId).OrderBy(d => d.InterestDate).ToListAsync());
        Assert.Equal(12, days.Count);
        Assert.All(days, d => Assert.Equal((10_000m, 3.65m, (short)365, 1m), (d.PrincipalBalance, d.AnnualRate, d.DaysInYear, d.InterestAmount)));
        Assert.NotNull(days[0].AccrualRunId);

        // Q-60: routine accrual isn't in the field-by-field audit log.
        Assert.False(await fixture.AsUser(System, (_, db) => db.AuditLogs.AnyAsync(a =>
            a.TableName == "LoanDailyInterest" || (a.TableName == "Loans" && a.RecordKey == loanId.ToString() && a.FieldName == nameof(Loan.InterestAccrued)))));
    }

    [Fact]
    public async Task A_payment_pays_interest_through_the_day_before_then_principal_and_moves_the_due_date()
    {
        var loanId = await CreateLoanAsync();
        await AccrueAsync(D(7, 31)); // July: 31 days = $31.00

        var paymentId = await PostAsync(loanId, 100m, D(8, 1));

        var p = Assert.Single(await PaymentsAsync(loanId));
        Assert.Equal((31m, 0m, 69m, 100m), (p.InterestAmount, p.LateFeeAmount, p.PrincipalAmount, p.TotalAmount));
        Assert.Equal((D(8, 1), D(9, 1), 1), (p.DueDateBefore, p.DueDateAfter, p.MonthsAdvanced));
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((9_931m, 0m, 31m, D(9, 1), D(8, 1)), (loan.PrincipalBalance, loan.InterestAccrued, loan.InterestPaid, loan.NextPaymentDueDate, loan.DateLastPaid));

        // Aug 1's interest is charged on the new balance (Q-61): 9,931 × 3.65% ÷ 365 = 0.9931.
        await AccrueAsync(D(8, 1));
        Assert.Equal(0.9931m, (await GetLoanAsync(loanId)).InterestAccrued);
        Assert.True(paymentId > 0);
    }

    [Fact]
    public async Task Posting_brings_interest_up_to_date_first_when_the_nightly_run_is_behind()
    {
        var loanId = await CreateLoanAsync(); // never accrued
        await PostAsync(loanId, 100m, D(7, 11)); // interest Jul 1–10 = $10.00

        var p = Assert.Single(await PaymentsAsync(loanId));
        Assert.Equal((10m, 90m), (p.InterestAmount, p.PrincipalAmount));
        Assert.Equal(D(7, 10), (await GetLoanAsync(loanId)).LastAccrualDate);
    }

    [Fact]
    public async Task A_backdated_payment_recharges_the_later_days_on_the_lower_balance_at_their_original_rate()
    {
        var loanId = await CreateLoanAsync();
        await AccrueAsync(D(8, 10)); // Jul 1 – Aug 10 = 41 days = $41.00
        // A later rate change applies to new days only; recalculated days keep the rate they were charged at.
        await fixture.AsUser(System, db => db.Loans.Where(l => l.LoanId == loanId).ExecuteUpdateAsync(u => u.SetProperty(l => l.CurrentInterestRate, 7.3m)));

        await PostAsync(loanId, 100m, D(8, 1)); // backdated

        var p = Assert.Single(await PaymentsAsync(loanId));
        Assert.Equal((31m, 69m), (p.InterestAmount, p.PrincipalAmount)); // interest through Jul 31
        var loan = await GetLoanAsync(loanId);
        // Aug 1–10 recharged on 9,931 at the original 3.65%: 10 × 0.9931.
        Assert.Equal((9_931m, 9.931m, D(8, 10)), (loan.PrincipalBalance, loan.InterestAccrued, loan.LastAccrualDate));
        var august = await fixture.AsUser(System, (_, db) => db.LoanDailyInterest.AsNoTracking()
            .Where(d => d.LoanId == loanId && d.InterestDate >= D(8, 1)).ToListAsync());
        Assert.Equal(10, august.Count);
        Assert.All(august, d => Assert.Equal((9_931m, 3.65m, 0.9931m), (d.PrincipalBalance, d.AnnualRate, d.InterestAmount)));
    }

    [Fact]
    public async Task Reversing_a_payment_puts_everything_back_and_reapplies_later_payments()
    {
        var loanId = await CreateLoanAsync();
        var first = await PostAsync(loanId, 100m, D(8, 1));   // interest 31, principal 69
        var second = await PostAsync(loanId, 50m, D(8, 15));  // interest 14 × 0.9931 = 13.90, principal 36.10

        await ReverseAsync(first);

        var payments = await PaymentsAsync(loanId);
        var reversed = payments.Single(p => p.PaymentId == first);
        Assert.True(reversed.IsReversed);
        Assert.Equal((31m, 69m), (reversed.InterestAmount, reversed.PrincipalAmount)); // kept as it was, for the record
        // Reapplied alone, the second payment pays interest Jul 1 – Aug 14 (45 days at $1.00) and $5 of principal.
        var later = payments.Single(p => p.PaymentId == second);
        Assert.Equal((45m, 5m, 50m), (later.InterestAmount, later.PrincipalAmount, later.TotalAmount));
        Assert.Equal((D(8, 1), D(8, 1), 0, 50m), (later.DueDateBefore, later.DueDateAfter, later.MonthsAdvanced, later.PartialAfter));

        var loan = await GetLoanAsync(loanId);
        Assert.Equal((9_995m, 45m, D(8, 1), 50m, D(8, 15)), (loan.PrincipalBalance, loan.InterestPaid, loan.NextPaymentDueDate, loan.PartialPaymentAmount, loan.DateLastPaid));

        await Assert.ThrowsAsync<ValidationException>(() => ReverseAsync(first)); // only once
    }

    [Fact]
    public async Task Paying_the_payoff_marks_the_loan_paid_off_and_more_than_that_is_refused()
    {
        var loanId = await CreateLoanAsync();
        var payoff = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PayoffAsync(loanId, D(7, 11)));
        Assert.Equal(10_010m, payoff); // principal + 10 days of interest

        var tooMuch = await Assert.ThrowsAsync<ValidationException>(() => PostAsync(loanId, 10_010.01m, D(7, 11)));
        Assert.Contains("$10,010.00", tooMuch.Message);

        var paymentId = await PostAsync(loanId, 10_010m, D(7, 11));
        var loan = await GetLoanAsync(loanId);
        Assert.Equal((LoanStatuses.PaidOff, (DateOnly?)D(7, 11), 0m), (loan.LoanStatus, loan.LoanClosedDate, loan.PrincipalBalance));

        await ReverseAsync(paymentId); // a returned payment
        loan = await GetLoanAsync(loanId);
        Assert.Equal((LoanStatuses.Active, (DateOnly?)null, 10_000m), (loan.LoanStatus, loan.LoanClosedDate, loan.PrincipalBalance));
    }

    [Fact]
    public async Task A_variable_loan_is_charged_each_days_schedule_rate_less_its_ach_discount()
    {
        var scheduleId = await fixture.AsUser(System, async (_, db) =>
        {
            var schedule = new VariableRateSchedule
            {
                Label = "Interest test " + Guid.NewGuid().ToString("N")[..8],
                Entries = [new() { StartDate = D(1, 1), EndDate = D(7, 5), Rate = 3.90m }, new() { StartDate = D(7, 6), Rate = 7.55m }],
            };
            db.Add(schedule);
            await db.SaveChangesAsync();
            return schedule.VariableRateScheduleId;
        });
        var loanId = await CreateLoanAsync(RateTypes.Variable, scheduleId, achDiscount: 0.25m);

        await AccrueAsync(D(7, 10));

        // Jul 1–5 at 3.65% ($1.00 a day), Jul 6–10 at 7.30% ($2.00 a day): Q-11, each day at that day's rate.
        var loan = await GetLoanAsync(loanId);
        Assert.Equal(15m, loan.InterestAccrued);
    }

    [Fact]
    public async Task Posting_and_reversing_need_their_own_permissions()
    {
        var loanId = await CreateLoanAsync();
        var poster = await AddUserAsync((nameof(Payment), FieldCatalog.CreateField, AccessLevels.Update)); // can't edit balances, but may post
        var viewer = await AddUserAsync((nameof(Payment), nameof(Payment.TotalAmount), AccessLevels.Inquiry));

        await Assert.ThrowsAsync<FieldPermissionException>(() => PostAsync(loanId, 100m, D(8, 1), viewer));
        var paymentId = await PostAsync(loanId, 100m, D(8, 1), poster);
        await Assert.ThrowsAsync<FieldPermissionException>(() => ReverseAsync(paymentId, poster));
        Assert.Equal(9_931m, (await GetLoanAsync(loanId)).PrincipalBalance); // $31 of interest, then $69 of principal
    }

    [Fact]
    public async Task Future_dated_and_oversized_payments_are_refused()
    {
        var loanId = await CreateLoanAsync();
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        await Assert.ThrowsAsync<ValidationException>(() => PostAsync(loanId, 100m, tomorrow));
        await Assert.ThrowsAsync<ValidationException>(() => PostAsync(loanId, 0m, D(8, 1)));
        await Assert.ThrowsAsync<ValidationException>(() => PostAsync(loanId, 10.001m, D(8, 1)));
    }
}
