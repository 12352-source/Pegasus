using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>Forgiveness batches, part 1 (R-123): saving a list from the query with each loan's amount, the preview, submitting it, and discarding it.</summary>
[Collection(DatabaseCollection.Name)]
public class ForgivenessBatchTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    // ---- the amount for one loan ----

    [Fact]
    public void A_fixed_amount_is_forgiven_only_where_the_loan_owes_that_much()
    {
        Assert.Equal(new ForgivenessPlan(250m, null, null), ForgivenessBatchService.Plan(ForgivenessMethods.Fixed, 250m, null, 1000m, 250m, LoanStatuses.Active));
        Assert.Equal(250m, ForgivenessBatchService.Plan(ForgivenessMethods.Fixed, 250m, null, 1000m, 900m, LoanStatuses.Deferred).Amount);
        var tooMuch = ForgivenessBatchService.Plan(ForgivenessMethods.Fixed, 250m, null, 1000m, 249.99m, LoanStatuses.Active);
        Assert.Equal(0m, tooMuch.Amount);
        Assert.Contains("less than the amount", tooMuch.SkipReason);
    }

    [Fact]
    public void A_percentage_is_of_the_original_amount_rounded_to_the_cent_and_cut_to_what_is_owed()
    {
        // 12.5% of 1,000.00 is 125.00, whatever the balance is, as long as it covers it.
        Assert.Equal(125m, ForgivenessBatchService.Plan(ForgivenessMethods.Percent, null, 12.5m, 1000m, 600m, LoanStatuses.Active).Amount);
        // 33.333333% of 100.01 = 33.3366... = 33.34 (to the cent).
        Assert.Equal(33.34m, ForgivenessBatchService.Plan(ForgivenessMethods.Percent, null, 33.333333m, 100.01m, 100.01m, LoanStatuses.Active).Amount);
        // More than is owed: cut to the balance, with a note.
        var cut = ForgivenessBatchService.Plan(ForgivenessMethods.Percent, null, 50m, 1000m, 120m, LoanStatuses.Active);
        Assert.Equal((120m, null, "Reduced to the current balance"), (cut.Amount, cut.SkipReason, cut.Note));
        Assert.Contains("less than a cent", ForgivenessBatchService.Plan(ForgivenessMethods.Percent, null, 0.000001m, 100m, 100m, LoanStatuses.Active).SkipReason);
    }

    [Fact]
    public void A_loan_that_is_paid_off_closed_or_owes_nothing_is_left_out()
    {
        foreach (var status in new[] { LoanStatuses.PaidOff, LoanStatuses.Closed })
            Assert.Contains("paid off or closed", ForgivenessBatchService.Plan(ForgivenessMethods.Fixed, 10m, null, 100m, 50m, status).SkipReason);
        Assert.Contains("owes nothing", ForgivenessBatchService.Plan(ForgivenessMethods.Percent, null, 10m, 100m, 0m, LoanStatuses.Active).SkipReason);
    }

    // ---- saving, submitting, discarding ----

    /// <summary>A new program that forgives by <paramref name="method"/> with three loans: A (original 1000.00, owes 1000.00), B (original 500.00, owes 80.00) and C (paid off).</summary>
    private async Task<(string Type, int A, int B, int C)> SetUpAsync(string method)
    {
        var code = NewCode();
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Forgiveness batch test" };
            var payCode = new PaymentApplicationCode { ApplicationCode = "F" + code[..8], Description = "Forgiveness test", ApplicationMethod = ApplicationMethods.Standard, AdvancesDueDate = false, IsForgiveness = true };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Forgiveness batch test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
                ForgivenessMethod = method, ForgivenessPaymentCode = payCode.ApplicationCode,
            };
            Loan NewLoan(string status, decimal original, decimal principal) => new()
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "FB-" + NewCode(), Lender = lender, Program = program,
                LoanStatus = status, LoanStatusDate = new DateOnly(2026, 6, 15), LoanOpenDate = new DateOnly(2026, 6, 15), OriginalPrincipalAmount = original,
                PrincipalBalance = principal, InterestStartDate = new DateOnly(2026, 7, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 0m,
                NextPaymentDueDate = new DateOnly(2026, 8, 1), PaymentDueDay = 1,
            };
            Loan a = NewLoan(LoanStatuses.Active, 1000m, 1000m), b = NewLoan(LoanStatuses.Active, 500m, 80m), c = NewLoan(LoanStatuses.PaidOff, 300m, 0m);
            db.AddRange(lender, payCode, program, a, b, c);
            await db.SaveChangesAsync();
            return (code, a.LoanId, b.LoanId, c.LoanId);
        });
    }

    private Task<T> AsAsync<T>(int user, Func<ForgivenessBatchService, Task<T>> action) => fixture.AsUser(user, (sp, _) => action(sp.GetRequiredService<ForgivenessBatchService>()));

    private async Task AsAsync(int user, Func<ForgivenessBatchService, Task> action) => await AsAsync(user, async s => { await action(s); return 0; });

    private Task<ForgivenessBatchDetail?> DetailAsync(int id) => AsAsync(System, s => s.GetAsync(id));

    [Fact]
    public async Task A_fixed_batch_lists_every_loan_with_its_amount_and_why_some_are_left_out()
    {
        var (type, a, b, c) = await SetUpAsync(ForgivenessMethods.Fixed);
        var id = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 100m, null, "Spring 2026 awards"));
        var detail = (await DetailAsync(id))!;

        Assert.Equal((ForgivenessBatchStatuses.Saved, 1, 1, 100m, "Spring 2026 awards"), (detail.Batch.Status, detail.Batch.LoanCount, detail.Batch.SkippedCount - 1, detail.Batch.TotalAmount, detail.Batch.Reason));
        Assert.Equal("$100.00 on each loan", detail.Batch.Rule);
        Assert.Equal($"loan type {type}", detail.Batch.FilterText);
        var byLoan = detail.Lines.ToDictionary(l => l.LoanId);
        Assert.Equal((ForgivenessBatchLoanStatuses.Pending, 100m, 1000m), (byLoan[a].Status, byLoan[a].PlannedAmount, byLoan[a].BalanceAtSave));
        Assert.Equal(ForgivenessBatchLoanStatuses.Skipped, byLoan[b].Status);          // it owes 80.00, less than 100.00
        Assert.Contains("less than the amount", byLoan[b].SkipReason);
        Assert.Equal(ForgivenessBatchLoanStatuses.Skipped, byLoan[c].Status);
        Assert.Contains("paid off or closed", byLoan[c].SkipReason);
    }

    [Fact]
    public async Task A_percentage_batch_uses_the_original_amount_and_cuts_to_the_balance()
    {
        var (type, a, b, _) = await SetUpAsync(ForgivenessMethods.Percent);
        var id = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), null, 20m, null));
        var detail = (await DetailAsync(id))!;
        var byLoan = detail.Lines.ToDictionary(l => l.LoanId);
        Assert.Equal(200m, byLoan[a].PlannedAmount);                            // 20% of 1,000.00
        Assert.Equal((80m, "Reduced to the current balance"), (byLoan[b].PlannedAmount, byLoan[b].Note)); // 20% of 500.00 = 100.00, but it owes 80.00
        Assert.Equal((2, 280m), (detail.Batch.LoanCount, detail.Batch.TotalAmount));
        Assert.Equal("20% of the original amount", detail.Batch.Rule);
    }

    [Fact]
    public async Task A_batch_needs_one_loan_type_the_right_method_and_a_sensible_value()
    {
        var (fixedType, _, _, _) = await SetUpAsync(ForgivenessMethods.Fixed);
        var (percentType, _, _, _) = await SetUpAsync(ForgivenessMethods.Percent);
        var (noneType, _, _, _) = await SetUpAsync(ForgivenessMethods.None);

        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(), 10m, null, null)));                       // no loan type
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: noneType), 10m, null, null)));    // method none
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: fixedType), null, null, null)));   // fixed, no amount
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: fixedType), 10.005m, null, null))); // fixed, 3 decimals
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: percentType), null, 0m, null)));   // percent, 0
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: percentType), null, 100.5m, null))); // percent, over 100
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: fixedType), 5000m, null, null)));  // nothing owes that much
    }

    [Fact]
    public async Task Submitting_checks_each_loan_again_and_records_who_and_when()
    {
        var (type, a, b, _) = await SetUpAsync(ForgivenessMethods.Fixed);
        var id = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 50m, null, null));
        var saved = (await DetailAsync(id))!;
        Assert.Equal(2, saved.Batch.LoanCount);

        // Loan B is paid off before the list is submitted.
        await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == b);
            (loan.LoanStatus, loan.PrincipalBalance) = (LoanStatuses.PaidOff, 0m);
            await db.SaveChangesAsync();
            return 0;
        });

        var submitted = await AsAsync(System, s => s.SubmitAsync(id, saved.Batch.RowVersion));
        Assert.Equal((ForgivenessBatchStatuses.Submitted, 1, 1, 50m), (submitted.Status, submitted.LoanCount, submitted.SkippedCount - 1, submitted.TotalAmount));
        Assert.Equal(System, await fixture.AsUser(System, async (_, db) => (await db.ForgivenessBatches.AsNoTracking().SingleAsync(x => x.ForgivenessBatchId == id)).SubmittedByUserId!.Value));
        Assert.NotNull(submitted.SubmittedAt);
        var lines = (await DetailAsync(id))!.Lines.ToDictionary(l => l.LoanId);
        Assert.Equal(ForgivenessBatchLoanStatuses.Skipped, lines[b].Status);
        Assert.Contains("Changed since the list was saved", lines[b].SkipReason);

        // A submitted batch can't be submitted or discarded again.
        var row = (await DetailAsync(id))!.Batch.RowVersion;
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SubmitAsync(id, row)));
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.DiscardAsync(id, row)));
    }

    [Fact]
    public async Task A_loan_already_in_a_submitted_batch_is_left_out_of_the_next_one()
    {
        var (type, a, _, _) = await SetUpAsync(ForgivenessMethods.Fixed);
        var first = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, null));
        await AsAsync(System, async s => await s.SubmitAsync(first, (await s.GetAsync(first))!.Batch.RowVersion));

        // Every loan that could be forgiven is already in the first batch, so a second list has nothing to forgive and says why.
        var ex = await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, null)));
        Assert.Contains($"already in submitted batch {first}", ex.Message);

        // Once the first batch is no longer open (here: a loan not on it), the other loans can still be listed. A new loan is added to show it.
        var third = await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == a);
            var extra = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "FB-" + NewCode(), LenderId = loan.LenderId, LoanTypeCode = loan.LoanTypeCode,
                LoanStatus = LoanStatuses.Active, LoanStatusDate = loan.LoanStatusDate, LoanOpenDate = loan.LoanOpenDate, OriginalPrincipalAmount = 100m, PrincipalBalance = 100m,
                InterestStartDate = loan.InterestStartDate, RateType = RateTypes.Fixed, CurrentInterestRate = 0m, NextPaymentDueDate = loan.NextPaymentDueDate, PaymentDueDay = 1,
            };
            db.Loans.Add(extra);
            await db.SaveChangesAsync();
            return extra.LoanId;
        });
        var second = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, null));
        var lines = (await DetailAsync(second))!.Lines.ToDictionary(l => l.LoanId);
        Assert.Equal(ForgivenessBatchLoanStatuses.Pending, lines[third].Status);
        Assert.Equal(ForgivenessBatchLoanStatuses.Skipped, lines[a].Status);
        Assert.Contains($"already in submitted batch {first}", lines[a].SkipReason);
    }

    [Fact]
    public async Task A_saved_batch_can_be_discarded_and_is_kept()
    {
        var (type, _, _, _) = await SetUpAsync(ForgivenessMethods.Fixed);
        var id = await AsAsync(System, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, null));
        await AsAsync(System, async s => await s.DiscardAsync(id, (await s.GetAsync(id))!.Batch.RowVersion));
        var kept = (await DetailAsync(id))!;
        Assert.Equal(ForgivenessBatchStatuses.Discarded, kept.Batch.Status);
        Assert.NotEmpty(kept.Lines);
        Assert.False(kept.CanSubmit);
    }

    // ---- who may do what ----

    private async Task<int> AddUserAsync(bool canSubmit, bool canSave = true)
    {
        var grants = new List<(string Entity, string Field, string Access)>
        {
            (nameof(ForgivenessBatch), nameof(ForgivenessBatch.ForgivenessBatchId), AccessLevels.Inquiry),
            (nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry), (nameof(Loan), nameof(Loan.LoanStatus), AccessLevels.Inquiry),
            (nameof(Loan), nameof(Loan.LoanTypeCode), AccessLevels.Inquiry), (nameof(Loan), nameof(Loan.CurrentInterestRate), AccessLevels.Inquiry),
            (nameof(Loan), nameof(Loan.PrincipalBalance), AccessLevels.Inquiry),
            (nameof(Person), nameof(Person.FirstName), AccessLevels.Inquiry), (nameof(Person), nameof(Person.LastName), AccessLevels.Inquiry),
        };
        if (canSave) grants.Add((nameof(ForgivenessBatch), FieldCatalog.CreateField, AccessLevels.Update));
        if (canSubmit) grants.Add((nameof(ForgivenessBatch), nameof(ForgivenessBatch.Status), AccessLevels.Update));
        return await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"fb-{Guid.NewGuid():N}@example.test", DisplayName = "Forgiveness tester" };
            user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
    }

    [Fact]
    public async Task Saving_and_submitting_each_need_their_own_permission()
    {
        var (type, _, _, _) = await SetUpAsync(ForgivenessMethods.Fixed);
        var saverOnly = await AddUserAsync(canSubmit: false);
        var submitter = await AddUserAsync(canSubmit: true);
        var viewerOnly = await AddUserAsync(canSubmit: false, canSave: false);

        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(viewerOnly, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, null)));

        // Someone who may add records saves the list (the list's rows are written for them); without Status = U they can't submit or discard it.
        var id = await AsAsync(saverOnly, s => s.SaveFromQueryAsync(new(LoanTypeCode: type), 10m, null, "by a person"));
        var detail = (await AsAsync(saverOnly, s => s.GetAsync(id)))!;
        Assert.False(detail.CanSubmit);
        Assert.Equal(3, detail.Batch.LoanCount + detail.Batch.SkippedCount);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(saverOnly, s => s.SubmitAsync(id, detail.Batch.RowVersion)));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(saverOnly, s => s.DiscardAsync(id, detail.Batch.RowVersion)));

        // Someone with Status = U submits it, and the batch says who.
        var forSubmitter = (await AsAsync(submitter, s => s.GetAsync(id)))!;
        Assert.True(forSubmitter.CanSubmit);
        var done = await AsAsync(submitter, s => s.SubmitAsync(id, forSubmitter.Batch.RowVersion));
        Assert.Equal(ForgivenessBatchStatuses.Submitted, done.Status);
        Assert.Equal("Forgiveness tester", done.SubmittedBy);
    }
}
