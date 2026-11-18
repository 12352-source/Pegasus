using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Reference;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>Deferment types, programs that load deferred, and the deferred loan (docs/02-data-model.md, "Deferred loans"; R-76, R-81, Q-131, Q-132).</summary>
[Collection(DatabaseCollection.Name)]
public class DeferredLoanTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static string NewSsn() => Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();
    private static DateOnly D(int month, int day) => new(2027, month, day);

    private sealed record Setup(string LenderCode, string ProgramCode, string TypeCode, int ApiClientId);

    /// <summary>A fixed 5% program (loans open and start interest 2026-11-01) that loads into a new deferment type.</summary>
    private async Task<Setup> SetUpAsync(int? defaultMonths = null, bool loadsDeferred = true)
    {
        var lenderCode = NewCode();
        var typeCode = NewCode();
        var programCode = await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = lenderCode, LenderName = "Deferred test lender" };
            var type = new DefermentType { DefermentTypeCode = typeCode, Description = "Test in school" };
            var program = new LoanProgram
            {
                LoanTypeCode = NewCode(), LoanProgramName = "Deferred test", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 5m, OnTimePaymentPercent = 90m,
                DefaultDefermentMonths = defaultMonths,
                LoadsIntoDefermentTypeCode = loadsDeferred ? typeCode : null,
                AllowedDefermentTypes = [new() { DefermentTypeCode = typeCode }],
            };
            db.AddRange(lender, type, program);
            await db.SaveChangesAsync();
            return program.LoanTypeCode;
        });
        var key = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().CreateAsync("Deferred test " + NewCode(), NewCode()));
        var client = (await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key)))!.ApiClientId;
        return new Setup(lenderCode, programCode, typeCode, client);
    }

    private static LoanLoadItem NewLoan(Setup s, DateOnly? repaymentStarts, bool withTerm = false) => new()
    {
        SourceLoanId = "SRC-" + NewCode(), LenderCode = s.LenderCode, LoanTypeCode = s.ProgramCode,
        LoanOpenDate = new DateOnly(2026, 11, 1), OriginalPrincipalAmount = 10000m, PrincipalBalance = 10000m,
        InterestStartDate = new DateOnly(2026, 11, 1), RepaymentTriggerDate = repaymentStarts,
        PaymentTerm = withTerm ? new() { ExpectedPaymentAmount = 150m, NumberOfPayments = 100 } : null,
        Borrower = new()
        {
            FirstName = "Dana", LastName = "Reyes", DateOfBirth = new DateOnly(2002, 3, 4), Ssn = NewSsn(),
            Addresses = [new() { Type = "MAILING", CountryCode = "US", Line1 = "1 Main St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
        },
    };

    private Task<LoanLoadItemResult> LoadAsync(Setup s, LoanLoadItem item) =>
        fixture.AsUser(System, async (sp, _) => (await sp.GetRequiredService<LoanLoadService>()
            .LoadAsync(new LoanLoadRequest { BatchId = "DEF-" + NewCode(), Loans = [item] }, s.ApiClientId)).Results[0]);

    private Task<Loan> LoanAsync(string number) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanNumber == number));

    private async Task<string> LoadedAsync(Setup s, DateOnly? repaymentStarts = null)
    {
        var result = await LoadAsync(s, NewLoan(s, repaymentStarts ?? D(3, 2)));
        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        return result.LoanNumber!;
    }

    private Task<T> Service<T, TService>(Func<TService, Task<T>> call) where TService : notnull =>
        fixture.AsUser(System, (sp, _) => call(sp.GetRequiredService<TService>()));

    [Fact]
    public async Task A_program_that_loads_deferred_makes_a_deferred_loan_with_no_terms_and_one_open_deferment()
    {
        var s = await SetUpAsync();
        var result = await LoadAsync(s, NewLoan(s, D(3, 2), withTerm: true));

        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        Assert.Null(result.PaymentTerm);
        Assert.Contains(result.Warnings, w => w.Field.EndsWith("paymentTerm") && w.Message.Contains("ignored")); // R-78
        var loan = await LoanAsync(result.LoanNumber!);
        Assert.Equal(LoanStatuses.Deferred, loan.LoanStatus);
        Assert.Null(loan.NextPaymentDueDate);
        Assert.Null(loan.PaymentDueDay);
        Assert.Null(loan.CurrentPaymentTermId);
        Assert.Equal(D(3, 2), loan.RepaymentTriggerDate);
        Assert.Null(loan.BillingGroupId); // not billed
        await fixture.AsUser(System, async db =>
        {
            Assert.False(await db.PaymentTerms.AnyAsync(t => t.LoanId == loan.LoanId));
            var deferment = await db.LoanDeferments.SingleAsync(d => d.LoanId == loan.LoanId);
            Assert.Equal((s.TypeCode, DefermentStatuses.Open, new DateOnly(2026, 11, 1), D(3, 1)),
                (deferment.DefermentTypeCode, deferment.Status, deferment.StartDate, deferment.ExpectedEndDate));
        });
    }

    [Fact]
    public async Task Without_a_date_the_program_default_months_decide_and_a_program_without_one_needs_the_date()
    {
        var withDefault = await SetUpAsync(defaultMonths: 6);
        var loaded = await LoadAsync(withDefault, NewLoan(withDefault, null));
        Assert.Equal(LoanLoadStatuses.Loaded, loaded.Status);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.InRange((await LoanAsync(loaded.LoanNumber!)).RepaymentTriggerDate!.Value, today.AddMonths(6).AddDays(-1), today.AddMonths(6).AddDays(1));

        var noDefault = await SetUpAsync();
        var refused = await LoadAsync(noDefault, NewLoan(noDefault, null));
        Assert.Equal(LoanLoadStatuses.Rejected, refused.Status);
        Assert.Contains(refused.Errors, e => e.Field.EndsWith("repaymentTriggerDate"));
        var early = await LoadAsync(noDefault, NewLoan(noDefault, new DateOnly(2026, 11, 1))); // not after the interest start date
        Assert.Equal(LoanLoadStatuses.Rejected, early.Status);
    }

    [Fact]
    public async Task A_program_that_doesnt_load_deferred_still_loads_into_repayment_and_ignores_the_date()
    {
        var s = await SetUpAsync(loadsDeferred: false);
        var result = await LoadAsync(s, NewLoan(s, D(3, 2), withTerm: true));
        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        var loan = await LoanAsync(result.LoanNumber!);
        Assert.Equal(LoanStatuses.Active, loan.LoanStatus);
        Assert.NotNull(loan.NextPaymentDueDate);
        Assert.Null(loan.RepaymentTriggerDate);
    }

    [Fact]
    public async Task A_deferred_loan_accrues_interest_takes_payments_without_moving_a_due_date_and_isnt_late_or_billed()
    {
        var s = await SetUpAsync();
        var number = await LoadedAsync(s);

        var accrual = await Service<AccrualSummary, AccrualService>(a => a.RunAsync(new DateOnly(2026, 11, 15), dryRun: false));
        Assert.True(accrual.Loans.Single(l => l.LoanNumber == number).Interest > 0m);

        // The late fee job leaves it alone: it has no due date, so it is never late.
        var delinquency = await Service<DelinquencySummary, DelinquencyService>(d => d.RunAsync(new DateOnly(2026, 11, 15), dryRun: false, [number]));
        Assert.Equal(0, delinquency.LoansChecked);
        Assert.Empty(delinquency.Fees);

        // A payment is accepted: it pays interest first, doesn't move a due date, and doesn't end the deferment (Q-132 a).
        var before = await LoanAsync(number);
        await Service<int, PaymentService>(p => p.PostAsync(before.LoanId, before.RowVersion, 100m, new DateOnly(2026, 11, 16), PaymentSources.Check, null));
        var after = await LoanAsync(number);
        Assert.Equal(LoanStatuses.Deferred, after.LoanStatus);
        Assert.Null(after.NextPaymentDueDate);
        Assert.True(after.InterestPaid > 0m);
        Assert.Equal(100m, after.InterestPaid + (before.PrincipalBalance - after.PrincipalBalance));
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == before.LoanId));
        Assert.Null(payment.DueDateBefore);
        Assert.Null(payment.DueDateAfter);
        Assert.Equal(0, payment.MonthsAdvanced);

        // Reversing it puts the loan back as it was.
        await Service<int, PaymentService>(async p => { await p.ReverseAsync(payment.PaymentId, payment.RowVersion); return 0; });
        var reversed = await LoanAsync(number);
        Assert.Equal((before.PrincipalBalance, LoanStatuses.Deferred, (DateOnly?)null), (reversed.PrincipalBalance, reversed.LoanStatus, reversed.NextPaymentDueDate));
    }

    [Fact]
    public async Task Staff_cant_bring_a_loan_out_of_deferment_by_changing_its_status()
    {
        var s = await SetUpAsync();
        var loan = await LoanAsync(await LoadedAsync(s));
        loan.LoanStatus = LoanStatuses.Active;
        var ex = await Assert.ThrowsAsync<ValidationException>(() => Service<int, LoanService>(async l => { await l.SaveAsync(loan); return 0; }));
        Assert.Contains("through a deferment", ex.Message);
    }

    [Fact]
    public async Task A_program_can_only_load_into_a_type_it_allows_and_a_type_in_use_cant_be_taken_off()
    {
        var s = await SetUpAsync(loadsDeferred: false);
        var other = NewCode();
        await fixture.AsUser(System, async db => { db.DefermentTypes.Add(new DefermentType { DefermentTypeCode = other, Description = "Other" }); await db.SaveChangesAsync(); });

        async Task Save(string? loadsInto)
        {
            var program = await fixture.AsUser(System, (_, db) => db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == s.ProgramCode));
            program.LoadsIntoDefermentTypeCode = loadsInto;
            await Service<int, LoanProgramService>(async p => { await p.SaveAsync(program, false); return 0; });
        }

        var notAllowed = await Assert.ThrowsAsync<ValidationException>(() => Save(other));
        Assert.Contains("allow", notAllowed.Message);
        await Save(s.TypeCode); // the program allows this one

        var inUse = await Assert.ThrowsAsync<ValidationException>(() =>
            Service<int, LoanProgramService>(async p => { await p.SetAllowedDefermentTypesAsync(s.ProgramCode, [other]); return 0; }));
        Assert.Contains("start in", inUse.Message);

        await Service<int, LoanProgramService>(async p => { await p.SetAllowedDefermentTypesAsync(s.ProgramCode, [s.TypeCode, other]); return 0; });
        var allowed = await Service<List<string>, LoanProgramService>(p => p.ListAllowedDefermentTypesAsync(s.ProgramCode));
        Assert.Equal(new[] { s.TypeCode, other }.Order(), allowed.Order());
    }

    [Fact]
    public async Task Deferment_types_are_added_checked_and_cant_be_deleted_once_a_loan_used_them()
    {
        var s = await SetUpAsync();
        await LoadedAsync(s);
        var code = NewCode();
        Task Add(DefermentType t) => Service<int, DefermentTypeService>(async d => { await d.SaveAsync(t, true); return 0; });

        await Add(new DefermentType { DefermentTypeCode = code.ToLowerInvariant(), Description = "Medical", PendingTermsDaysBefore = 30 });
        var types = await Service<List<DefermentType>, DefermentTypeService>(d => d.ListAsync());
        Assert.Equal(30, types.Single(t => t.DefermentTypeCode == code).PendingTermsDaysBefore); // saved as a capital
        await Assert.ThrowsAsync<ValidationException>(() => Add(new DefermentType { DefermentTypeCode = code, Description = "Again" }));
        await Assert.ThrowsAsync<ValidationException>(() => Add(new DefermentType { DefermentTypeCode = NewCode(), Description = "Too long", PendingTermsDaysBefore = 400 }));

        var used = types.Single(t => t.DefermentTypeCode == s.TypeCode);
        var refused = await Assert.ThrowsAsync<ValidationException>(() =>
            Service<int, DefermentTypeService>(async d => { await d.DeleteAsync(used.DefermentTypeCode, used.RowVersion); return 0; }));
        Assert.Contains("can't be deleted", refused.Message);
    }
}
