using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The transaction journal and the cash/non-cash check (docs/09-reports.md). The test loan is the one in
/// PaymentAndInterestTests: $10,000 at 3.65%, so $1.00 of interest a day, from 2026-07-01.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class CashNonCashTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);

    /// <summary>A loan as the loan load would leave it, with its LOAD journal row.</summary>
    private async Task<(int LoanId, int LenderId)> CreateLoanAsync()
    {
        var code = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Cash test " + code };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Cash test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 3.65m, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(1_000_000, 4_999_999)), SourceLoanId = "CASH-" + code,
                Lender = lender, Program = program, LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15),
                OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m, InterestStartDate = D(7, 1), RateType = RateTypes.Fixed,
                CurrentInterestRate = 3.65m, NextPaymentDueDate = D(8, 1), PaymentDueDay = 1,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(8, 1) };
            db.AddRange(lender, program, loan, term);
            db.LoanTransactions.Add(new LoanTransaction { Loan = loan, TransactionType = TransactionTypes.Load, PrincipalChange = 10_000m, EffectiveDate = D(6, 15) });
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return (loan.LoanId, lender.LenderId);
        });
    }

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task<List<LoanTransaction>> JournalAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().Where(t => t.LoanId == loanId).OrderBy(t => t.LoanTransactionId).ToListAsync());

    private Task AccrueAsync(DateOnly asOf) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AccrualService>().RunAsync(asOf, dryRun: false));

    private async Task<int> PostAsync(int loanId, decimal amount, DateOnly effective, string source = PaymentSources.Check)
    {
        var loan = await GetLoanAsync(loanId);
        return await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, effective, source));
    }

    private async Task ReverseAsync(int paymentId)
    {
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<PaymentService>().ReverseAsync(paymentId, payment.RowVersion); return 0; });
    }

    /// <summary>Post, backdate and reverse: every kind of journal row a payment can cause.</summary>
    private async Task ServiceTheLoanAsync(int loanId)
    {
        await AccrueAsync(D(7, 31));
        var first = await PostAsync(loanId, 100m, D(8, 1));
        await AccrueAsync(D(8, 20));
        await PostAsync(loanId, 60m, D(8, 10), PaymentSources.Ach); // backdated before the interest already charged
        await PostAsync(loanId, 25m, D(7, 20));                     // earlier than the first payment: re-splits it
        await ReverseAsync(first);
    }

    private Task<EndOfDayResult> EndOfDayAsync(DateOnly day) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<EndOfDayService>().RunAsync(day, day.ToDateTime(TimeOnly.MinValue).AddDays(1)));

    /// <summary>A business day after every run so far: the runs are shared by all tests in this database.</summary>
    private async Task<DateOnly> NextBusinessDayAsync() =>
        (await fixture.AsUser(System, (_, db) => db.CashNonCashRuns.MaxAsync(r => (DateOnly?)r.BusinessDate)))?.AddDays(1) ?? new DateOnly(2030, 1, 1);

    private Task<List<CashNonCashAdvice>> AdvicesAsync(int? runId, int loanId) =>
        fixture.AsUser(System, (_, db) => db.CashNonCashAdvices.AsNoTracking().Where(a => a.CashNonCashRunId == runId && a.LoanId == loanId)
            .OrderBy(a => a.Balance).ToListAsync());

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var login = $"cash-{Guid.NewGuid():N}@example.test";
        var user = new AppUser { AdLogin = login, DisplayName = login };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    [Fact]
    public async Task The_journal_explains_every_balance_change_including_backdating_and_reversals()
    {
        var (loanId, _) = await CreateLoanAsync();
        await ServiceTheLoanAsync(loanId);

        var journal = await JournalAsync(loanId);
        var loan = await GetLoanAsync(loanId);
        // The loan started from nothing, so the journal adds up to its balances exactly.
        Assert.Equal(loan.PrincipalBalance, journal.Sum(t => t.PrincipalChange));
        Assert.Equal(loan.InterestAccrued, journal.Sum(t => t.InterestChange));
        Assert.Equal(loan.LateFeeAssessed - loan.LateFeePaid, journal.Sum(t => t.LateFeeChange));

        var types = journal.Select(t => t.TransactionType).ToHashSet();
        Assert.Superset(new HashSet<string> { TransactionTypes.Load, TransactionTypes.Interest, TransactionTypes.Payment, TransactionTypes.Recalc, TransactionTypes.Reversal }, types);
        var reversal = Assert.Single(journal, t => t.TransactionType == TransactionTypes.Reversal);
        Assert.True(reversal.PrincipalChange > 0); // puts back what the payment had paid
        Assert.All(journal.Where(t => t.TransactionType is TransactionTypes.Payment or TransactionTypes.Reversal), t => Assert.NotNull(t.PaymentId));
        Assert.NotNull(Assert.Single(journal, t => t.TransactionType == TransactionTypes.Interest && t.EffectiveDate == D(7, 31)).AccrualRunId);
    }

    [Fact]
    public async Task End_of_day_finds_no_advices_when_every_change_has_a_transaction_and_flags_one_that_doesnt()
    {
        var (loanId, lenderId) = await CreateLoanAsync();
        var day = await NextBusinessDayAsync();
        await EndOfDayAsync(day); // the first run ever is a baseline; later ones check

        await ServiceTheLoanAsync(loanId);
        var clean = await EndOfDayAsync(day.AddDays(1));
        Assert.False(clean.IsBaseline);
        Assert.Empty(await AdvicesAsync(clean.CashNonCashRunId, loanId));
        var loan = await GetLoanAsync(loanId);
        var snapshot = await fixture.AsUser(System, (_, db) => db.LoanBalanceSnapshots.AsNoTracking().SingleAsync(s => s.BusinessDate == day.AddDays(1) && s.LoanId == loanId));
        Assert.Equal((loan.PrincipalBalance, loan.InterestAccrued, lenderId), (snapshot.PrincipalBalance, snapshot.InterestBalance, snapshot.LenderId));

        // Something goes wrong: the balance is changed straight in the database, and a journal row is saved on its own.
        await fixture.AsUser(System, async db =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Loans SET PrincipalBalance = PrincipalBalance - 1 WHERE LoanId = {loanId}");
            db.LoanTransactions.Add(new LoanTransaction { LoanId = loanId, TransactionType = TransactionTypes.Adjust, InterestChange = 0.5m, EffectiveDate = D(9, 1) });
            await db.SaveChangesAsync();
        });
        var flagged = await EndOfDayAsync(day.AddDays(2));
        var advices = await AdvicesAsync(flagged.CashNonCashRunId, loanId);
        Assert.Equal(2, advices.Count);
        Assert.Equal((AdviceTypes.NoBalanceChange, 0m, 0.5m, -0.5m), (advices[0].AdviceType, advices[0].BalanceChange, advices[0].TransactionTotal, advices[0].Difference));
        Assert.Equal((BalanceNames.Principal, AdviceTypes.NoTransaction, -1m), (advices[1].Balance, advices[1].AdviceType, advices[1].Difference));
        Assert.All(advices, a => Assert.Equal(AdviceStatuses.Open, a.Status));

        // Each day is checked once, in order.
        Assert.True((await EndOfDayAsync(day.AddDays(2))).AlreadyDone);
        await Assert.ThrowsAsync<InvalidOperationException>(() => EndOfDayAsync(day.AddDays(-5)));

        // The next day starts from the tampered balance, so the same problem isn't reported twice.
        var next = await EndOfDayAsync(day.AddDays(3));
        Assert.Empty(await AdvicesAsync(next.CashNonCashRunId, loanId));
    }

    [Fact]
    public async Task The_report_shows_the_lenders_day_and_staff_with_permission_review_advices()
    {
        var (loanId, lenderId) = await CreateLoanAsync();
        var day = await NextBusinessDayAsync();
        await EndOfDayAsync(day);
        await ServiceTheLoanAsync(loanId);
        var clean = await EndOfDayAsync(day.AddDays(1));

        var viewer = await AddUserAsync((nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.AdviceType), AccessLevels.Inquiry));
        var reviewer = await AddUserAsync(
            (nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.Status), AccessLevels.Update),
            (nameof(CashNonCashAdvice), nameof(CashNonCashAdvice.ReviewNote), AccessLevels.Update));
        var nobody = await AddUserAsync((nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry));

        var report = (await fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<CashNonCashReportService>().GetAsync(clean.CashNonCashRunId!.Value, lenderId)))!;
        Assert.True(report.AddsUp);
        Assert.Empty(report.Advices);
        Assert.Equal(new BalanceTotals(10_000m, 0m, 0m), report.Opening); // as the baseline recorded it
        var loan = await GetLoanAsync(loanId);
        Assert.Equal(new BalanceTotals(loan.PrincipalBalance, loan.InterestAccrued, 0m), report.Closing);
        Assert.Contains(report.Activity, a => a is { TransactionType: TransactionTypes.Payment, Source: PaymentSources.Ach });
        Assert.Contains(report.Activity, a => a is { TransactionType: TransactionTypes.Payment, Source: PaymentSources.Check });
        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(CashNonCashPdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        var lines = await fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<CashNonCashReportService>().TransactionsAsync(clean.CashNonCashRunId!.Value, lenderId));
        Assert.Equal(report.Activity.Sum(a => a.Count), lines.Count);

        // Loan detail: the loan's opening + its transactions = its closing, split into cash and non-cash.
        var detail = await fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<CashNonCashReportService>().LoanDetailAsync(clean.CashNonCashRunId!.Value, lenderId));
        var mine = Assert.Single(detail, l => l.LoanId == loanId);
        Assert.Equal((new BalanceTotals(10_000m, 0m, 0m), report.Closing, false), (mine.Opening, mine.Closing, mine.HasAdvice));
        Assert.Equal(mine.Closing, mine.Opening + mine.Cash + mine.NonCash);
        Assert.True(mine.IsIn(LoanDetailView.CashActivity));
        Assert.False(mine.IsIn(LoanDetailView.Advices));
        Assert.True(mine.Cash.Principal < 0); // payments brought the principal down
        Assert.Equal(lines.Count, mine.Transactions.Count);
        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(
            CashNonCashPdf.Build(report, detail, LoanDetailView.AllChanged, "America/Chicago", DateTime.Now), 0, 4));
        var csv = global::System.Text.Encoding.UTF8.GetString(CashNonCashReportService.LoanDetailCsv(report, detail));
        Assert.Contains(mine.LoanNumber, csv);

        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            fixture.AsUser(nobody, (sp, _) => sp.GetRequiredService<CashNonCashReportService>().GetAsync(clean.CashNonCashRunId!.Value, lenderId)));

        // An advice, then its review.
        await fixture.AsUser(System, db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Loans SET PrincipalBalance = PrincipalBalance + 2 WHERE LoanId = {loanId}"));
        var flagged = await EndOfDayAsync(day.AddDays(2));
        var advice = Assert.Single(await AdvicesAsync(flagged.CashNonCashRunId, loanId));
        Assert.True(await fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<CashNonCashReportService>().OpenAdviceCountAsync()) > 0);

        Task Review(int user, string? note) => fixture.AsUser(user, async (sp, _) =>
        {
            await sp.GetRequiredService<CashNonCashReportService>().ReviewAsync(advice.CashNonCashAdviceId, advice.RowVersion, note);
            return 0;
        });
        await Assert.ThrowsAsync<FieldPermissionException>(() => Review(viewer, "looked"));
        await Assert.ThrowsAsync<ValidationException>(() => Review(reviewer, "  "));
        await Review(reviewer, "Test: changed directly in the database.");

        var reviewed = Assert.Single(await AdvicesAsync(flagged.CashNonCashRunId, loanId));
        Assert.Equal((AdviceStatuses.Reviewed, reviewer), (reviewed.Status, reviewed.ReviewedByUserId));
        Assert.NotNull(reviewed.ReviewedAtUtc);
    }

    [Fact]
    public async Task Settings_have_defaults_and_only_administrators_change_them()
    {
        var admin = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"admin-{Guid.NewGuid():N}@example.test", DisplayName = "Admin", IsAdmin = true };
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
        var clerk = await AddUserAsync();
        Task<TimeOnly> Cutoff() => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<SystemSettingService>().BusinessDayCutoffAsync());
        Task Save(int user, string? value) => fixture.AsUser(user, async (sp, _) =>
        {
            await sp.GetRequiredService<SystemSettingService>().SaveAsync(SystemSettingService.BusinessDayCutoff, value);
            return 0;
        });

        Assert.Equal(TimeOnly.MinValue, await Cutoff()); // midnight until set (Q-84)
        await Assert.ThrowsAsync<FieldPermissionException>(() => Save(clerk, "17:00"));
        await Assert.ThrowsAsync<ValidationException>(() => Save(admin, "5pm"));
        await Save(admin, "17:00");
        Assert.Equal(new TimeOnly(17, 0), await Cutoff());
        await Save(admin, "");
        Assert.Equal(TimeOnly.MinValue, await Cutoff());
    }
}
