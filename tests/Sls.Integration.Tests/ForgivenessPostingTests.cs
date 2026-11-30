using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Reporting;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>Forgiveness batches, part 2 (R-123): the nightly run that posts a submitted batch's saved list.</summary>
[Collection(DatabaseCollection.Name)]
public class ForgivenessPostingTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static readonly DateOnly Today = D(11, 30);

    private sealed record Setup(string Type, string PayCode, int A, int B);

    /// <summary>A 0% program that forgives by <paramref name="method"/>, with loans A (original 1000.00, principal 1000.00) and B (original 500.00, principal 300.00 and a $20.00 late fee owed).</summary>
    private async Task<Setup> SetUpAsync(string method = ForgivenessMethods.Fixed, bool withPayCode = true)
    {
        var code = NewCode();
        var payCode = "F" + code[..8];
        return await fixture.AsUser(System, async (_, db) =>
        {
            var lender = new Lender { LenderCode = code, LenderName = "Forgiveness posting test" };
            var forgiveness = new PaymentApplicationCode { ApplicationCode = payCode, Description = "Forgiveness", ApplicationMethod = ApplicationMethods.Standard, AdvancesDueDate = false, IsForgiveness = true };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Forgiveness posting test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 0m, ZeroRateAllowed = true, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
                ForgivenessMethod = method, ForgivenessPaymentCode = withPayCode ? payCode : null,
            };
            Loan NewLoan(decimal original, decimal principal) => new()
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(5_000_000, 9_999_999)), SourceLoanId = "FP-" + NewCode(), Lender = lender, Program = program,
                LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15), OriginalPrincipalAmount = original, PrincipalBalance = principal,
                InterestStartDate = D(7, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 0m, NextPaymentDueDate = D(12, 1), PaymentDueDay = 1,
                DateLastPaid = D(10, 1), PartialPaymentAmount = 0m,
            };
            Loan a = NewLoan(1000m, 1000m), b = NewLoan(500m, 300m);
            b.LateFeeAssessed = 20m;
            db.AddRange(lender, forgiveness, program, a, b);
            await db.SaveChangesAsync();
            foreach (var loan in new[] { a, b })
            {
                var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(12, 1) };
                db.Add(term);
                await db.SaveChangesAsync();
                loan.CurrentPaymentTermId = term.PaymentTermId;
            }
            await db.SaveChangesAsync();
            return new Setup(code, payCode, a.LoanId, b.LoanId);
        });
    }

    private Task<T> BatchesAsync<T>(Func<ForgivenessBatchService, Task<T>> action) => fixture.AsUser(System, (sp, _) => action(sp.GetRequiredService<ForgivenessBatchService>()));

    private Task<ForgivenessPostingSummary> RunAsync(bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ForgivenessPostingService>().RunAsync(dryRun, Today));

    /// <summary>Saves a batch for the program (a fixed amount, or a percent) and submits it. Returns the batch number.</summary>
    private async Task<int> SubmittedAsync(Setup s, decimal? amount, decimal? percent = null)
    {
        var id = await BatchesAsync(b => b.SaveFromQueryAsync(new(LoanTypeCode: s.Type), amount, percent, "test"));
        await BatchesAsync(async b => await b.SubmitAsync(id, (await b.GetAsync(id))!.Batch.RowVersion));
        return id;
    }

    /// <summary>Only the batches of this test: other tests' submitted batches are also waiting on the shared database.</summary>
    private static ForgivenessPostingBatch Of(ForgivenessPostingSummary summary, int batchId) => summary.Batches.Single(b => b.ForgivenessBatchId == batchId);

    [Fact]
    public async Task A_submitted_batch_is_posted_as_a_non_cash_forgiveness_that_leaves_the_due_date_and_last_paid_date_alone()
    {
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m); // A owes 1000.00 and B owes 320.00 (300.00 + the 20.00 late fee): both qualify
        var result = Of(await RunAsync(), id);

        Assert.Equal((2, 0, 0, 200m, true, null), (result.Posted, result.Skipped, result.Failed, result.Amount, result.Finished, result.Problem));
        await fixture.AsUser(System, async (_, db) =>
        {
            var a = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A);
            Assert.Equal(900m, a.PrincipalBalance);
            Assert.Equal((D(12, 1), D(10, 1)), (a.NextPaymentDueDate!.Value, a.DateLastPaid!.Value)); // a forgiveness isn't a payment by the borrower

            // B: the standard order, late fees first: 20.00 late fee, then 80.00 principal.
            var b = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B);
            Assert.Equal(220m, b.PrincipalBalance);
            Assert.Equal(20m, b.LateFeePaid);

            var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == s.B);
            Assert.Equal((true, s.PayCode, 20m, 80m, PaymentSources.Other, false), (payment.IsForgiveness, payment.ApplicationCode, payment.LateFeeAmount, payment.PrincipalAmount, payment.PaymentSource, payment.AdvancesDueDate));

            // Non-cash in the journal.
            var journal = await db.LoanTransactions.AsNoTracking().Where(t => t.LoanId == s.A && t.TransactionType != TransactionTypes.Load).ToListAsync();
            var row = Assert.Single(journal, t => t.TransactionType == TransactionTypes.Forgive);
            Assert.Equal(-100m, row.PrincipalChange);
            Assert.False(TransactionTypes.IsCash(row.TransactionType));
            Assert.DoesNotContain(journal, t => t.TransactionType == TransactionTypes.Payment);

            // The batch and its rows say what happened.
            var batch = await db.ForgivenessBatches.AsNoTracking().Include(x => x.Loans).SingleAsync(x => x.ForgivenessBatchId == id);
            Assert.Equal((ForgivenessBatchStatuses.Posted, 2, 200m), (batch.Status, batch.LoanCount, batch.TotalAmount));
            Assert.NotNull(batch.PostedAtUtc);
            Assert.All(batch.Loans, l => Assert.NotNull(l.PaymentId));
            Assert.All(batch.Loans, l => Assert.Equal(ForgivenessBatchLoanStatuses.Posted, l.Status));
            return 0;
        });
    }

    [Fact]
    public async Task Running_again_forgives_nobody_twice()
    {
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m);
        await RunAsync();
        var again = await RunAsync();
        Assert.DoesNotContain(again.Batches, b => b.ForgivenessBatchId == id); // the batch is finished, so it isn't picked up again
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(1, await db.Payments.CountAsync(p => p.LoanId == s.A));
            Assert.Equal(900m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A)).PrincipalBalance);
            return 0;
        });
    }

    [Fact]
    public async Task A_loan_that_no_longer_qualifies_is_skipped_with_the_reason_and_the_rest_are_posted()
    {
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m);
        await fixture.AsUser(System, async (_, db) => // B is paid down to $50.00 after the batch was submitted: it owes less than the amount
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == s.B);
            (loan.PrincipalBalance, loan.LateFeeAssessed) = (50m, 0m);
            await db.SaveChangesAsync();
            return 0;
        });
        var result = Of(await RunAsync(), id);
        Assert.Equal((1, 1, 0, true), (result.Posted, result.Skipped, result.Failed, result.Finished));
        await fixture.AsUser(System, async (_, db) =>
        {
            var row = await db.ForgivenessBatchLoans.AsNoTracking().SingleAsync(l => l.ForgivenessBatchId == id && l.LoanId == s.B);
            Assert.Equal(ForgivenessBatchLoanStatuses.Skipped, row.Status);
            Assert.Contains("Changed since the batch was submitted", row.SkipReason);
            Assert.Equal(0, await db.Payments.CountAsync(p => p.LoanId == s.B));
            return 0;
        });
    }

    [Fact]
    public async Task A_percentage_is_cut_to_what_is_owed_when_the_balance_fell_since_the_list_was_saved()
    {
        var s = await SetUpAsync(ForgivenessMethods.Percent);
        var id = await SubmittedAsync(s, null, 20m); // 20% of 1000.00 = 200.00 on A; 20% of 500.00 = 100.00 on B
        await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == s.B);
            (loan.PrincipalBalance, loan.LateFeeAssessed) = (60m, 0m);
            await db.SaveChangesAsync();
            return 0;
        });
        var result = Of(await RunAsync(), id);
        Assert.Equal((2, 260m), (result.Posted, result.Amount)); // 200.00 and 60.00
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(0m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B)).PrincipalBalance);
            return 0;
        });
    }

    [Fact]
    public async Task A_dry_run_changes_nothing()
    {
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m);
        var result = Of(await RunAsync(dryRun: true), id);
        Assert.Equal((2, 200m, false), (result.Posted, result.Amount, result.Finished));
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(ForgivenessBatchStatuses.Submitted, (await db.ForgivenessBatches.AsNoTracking().SingleAsync(b => b.ForgivenessBatchId == id)).Status);
            Assert.Equal(0, await db.Payments.CountAsync(p => p.LoanId == s.A || p.LoanId == s.B));
            return 0;
        });
    }

    [Fact]
    public async Task A_program_without_its_forgiveness_code_posts_nothing_and_says_so()
    {
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m);
        await fixture.AsUser(System, async (_, db) => // the code is taken off the program after the batch was submitted
        {
            (await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == s.Type)).ForgivenessPaymentCode = null;
            await db.SaveChangesAsync();
            return 0;
        });
        var summary = await RunAsync();
        var result = Of(summary, id);
        Assert.Contains("no active forgiveness payment code", result.Problem);
        Assert.True(summary.NeedsAttention);
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(ForgivenessBatchStatuses.Submitted, (await db.ForgivenessBatches.AsNoTracking().SingleAsync(b => b.ForgivenessBatchId == id)).Status);
            Assert.Equal(0, await db.Payments.CountAsync(p => p.LoanId == s.A));
            return 0;
        });
    }

    [Fact]
    public async Task A_batch_cannot_be_saved_for_a_program_with_no_forgiveness_code()
    {
        var s = await SetUpAsync(withPayCode: false);
        var ex = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => BatchesAsync(b => b.SaveFromQueryAsync(new(LoanTypeCode: s.Type), 100m, null, null)));
        Assert.Contains("no forgiveness payment code", ex.Message);
    }

    [Fact]
    public async Task A_forgiveness_is_not_counted_as_a_payment_on_the_next_bill()
    {
        // The bill's "payments received" list leaves forgiveness out; checked here at the query level the bill uses.
        var s = await SetUpAsync();
        var id = await SubmittedAsync(s, 100m);
        Of(await RunAsync(), id);
        await fixture.AsUser(System, async (_, db) =>
        {
            var received = await db.Payments.AsNoTracking().Where(p => p.LoanId == s.A && !p.IsReversed && !p.IsForgiveness).CountAsync();
            Assert.Equal(0, received);
            Assert.Equal(1, await db.Payments.CountAsync(p => p.LoanId == s.A && p.IsForgiveness));
            return 0;
        });
    }

    // ---- reversal (R-124) ----

    /// <summary>Posts a fixed-amount batch and returns its number.</summary>
    private async Task<int> PostedAsync(Setup s, decimal amount)
    {
        var id = await SubmittedAsync(s, amount);
        Of(await RunAsync(), id);
        return id;
    }

    private Task<int> RowOfAsync(int batchId, int loanId) =>
        fixture.AsUser(System, async (_, db) => (await db.ForgivenessBatchLoans.AsNoTracking().SingleAsync(l => l.ForgivenessBatchId == batchId && l.LoanId == loanId)).ForgivenessBatchLoanId);

    private Task<byte[]> RowVersionOfRowAsync(int rowId) =>
        fixture.AsUser(System, async (_, db) => (await db.ForgivenessBatchLoans.AsNoTracking().SingleAsync(l => l.ForgivenessBatchLoanId == rowId)).RowVersion);

    private async Task<int> UserWithAsync(params (string Entity, string Field, string Access)[] grants) => await fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"rv-{Guid.NewGuid():N}@example.test", DisplayName = "Reversal tester" };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private static readonly (string, string, string) CanReverseForgiveness = (nameof(ForgivenessBatch), nameof(ForgivenessBatch.ReversedAtUtc), AccessLevels.Update);
    private static readonly (string, string, string) CanReversePayments = (nameof(Payment), nameof(Payment.IsReversed), AccessLevels.Update);

    [Fact]
    public async Task Reversing_one_loan_puts_its_balances_back_and_leaves_the_rest_forgiven()
    {
        var s = await SetUpAsync();
        var id = await PostedAsync(s, 100m); // A: 1000.00 -> 900.00;  B: 20.00 late fee + 80.00 principal
        var rowB = await RowOfAsync(id, s.B);
        await BatchesAsync(async b => { await b.ReverseLoanAsync(rowB, await RowVersionOfRowAsync(rowB), "Forgiven in error", byMistake: true); return 0; });

        await fixture.AsUser(System, async (_, db) =>
        {
            var b = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B);
            Assert.Equal((300m, 0m), (b.PrincipalBalance, b.LateFeePaid));
            Assert.Equal(900m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A)).PrincipalBalance); // A is still forgiven

            var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == s.B);
            Assert.Equal((true, ReversalReasons.Error), (payment.IsReversed, payment.ReversalReason)); // kept in the history, marked reversed
            var journal = await db.LoanTransactions.AsNoTracking().Where(t => t.LoanId == s.B).Select(t => t.TransactionType).ToListAsync();
            Assert.Contains(TransactionTypes.Forgive, journal);
            Assert.Contains(TransactionTypes.ForgiveReversal, journal);
            Assert.DoesNotContain(TransactionTypes.Reversal, journal); // not the cash reversal
            Assert.False(TransactionTypes.IsCash(TransactionTypes.ForgiveReversal));

            var events = await db.LoanEvents.AsNoTracking().Where(e => e.LoanId == s.B && e.EventType == LoanEventTypes.Forgiven).Select(e => e.Summary).ToListAsync();
            Assert.Contains(events, e => e.StartsWith("Forgiven: "));
            Assert.Contains(events, e => e.StartsWith("Forgiveness reversed: "));

            var batch = await db.ForgivenessBatches.AsNoTracking().Include(x => x.Loans).SingleAsync(x => x.ForgivenessBatchId == id);
            Assert.Equal(ForgivenessBatchStatuses.Posted, batch.Status);                    // A is still forgiven
            Assert.Equal("Forgiven in error", batch.ReversalReason);
            Assert.Equal(ForgivenessBatchLoanStatuses.Reversed, batch.Loans.Single(l => l.LoanId == s.B).Status);
            Assert.Equal(ForgivenessBatchLoanStatuses.Posted, batch.Loans.Single(l => l.LoanId == s.A).Status);
            return 0;
        });

        // It can't be reversed twice.
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => BatchesAsync(async b => { await b.ReverseLoanAsync(rowB, await RowVersionOfRowAsync(rowB), "again", false); return 0; }));
    }

    [Fact]
    public async Task Reversing_a_batch_reverses_every_loan_and_marks_it_reversed()
    {
        var s = await SetUpAsync();
        var id = await PostedAsync(s, 100m);
        var result = await BatchesAsync(async b => await b.ReverseBatchAsync(id, (await b.GetAsync(id))!.Batch.RowVersion, "Wrong list", byMistake: true));
        Assert.Equal((2, 0, true), (result.Reversed, result.Problems.Count, result.BatchReversed));
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal((1000m, 300m), ((await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A)).PrincipalBalance, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B)).PrincipalBalance));
            var batch = await db.ForgivenessBatches.AsNoTracking().Include(x => x.Loans).SingleAsync(x => x.ForgivenessBatchId == id);
            Assert.Equal((ForgivenessBatchStatuses.Reversed, "Wrong list", System), (batch.Status, batch.ReversalReason, batch.ReversedByUserId!.Value));
            Assert.NotNull(batch.ReversedAtUtc);
            Assert.All(batch.Loans, l => Assert.Equal(ForgivenessBatchLoanStatuses.Reversed, l.Status));
            return 0;
        });
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => BatchesAsync(async b => await b.ReverseBatchAsync(id, (await b.GetAsync(id))!.Batch.RowVersion, "again", false)));
    }

    [Fact]
    public async Task A_loan_forgiven_to_zero_is_active_again_when_the_forgiveness_is_reversed()
    {
        var s = await SetUpAsync();
        var first = await PostedAsync(s, 300m); // B owes 320.00 (300.00 + a 20.00 late fee): this takes the late fee and 280.00 of principal
        var second = await PostedAsync(s, 20m); // and this takes the last 20.00 of principal: B is paid off by forgiveness
        await fixture.AsUser(System, async (_, db) =>
        {
            var b = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B);
            Assert.Equal((0m, LoanStatuses.PaidOff), (b.PrincipalBalance, b.LoanStatus));
            return 0;
        });
        var row = await RowOfAsync(second, s.B);
        await BatchesAsync(async b => { await b.ReverseLoanAsync(row, await RowVersionOfRowAsync(row), "Oops", false); return 0; });
        await fixture.AsUser(System, async (_, db) =>
        {
            var b = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.B);
            Assert.Equal((20m, LoanStatuses.Active), (b.PrincipalBalance, b.LoanStatus));
            return 0;
        });
    }

    [Fact]
    public async Task Reversing_a_forgiveness_needs_its_own_permission_and_a_reason()
    {
        var s = await SetUpAsync();
        var id = await PostedAsync(s, 100m);
        var row = await RowOfAsync(id, s.A);
        var version = await RowVersionOfRowAsync(row); // fetched before acting as a user: a nested AsUser would reset the user to SYSTEM

        var paymentsOnly = await UserWithAsync(CanReversePayments);
        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() => fixture.AsUser(paymentsOnly, async (sp, _) =>
        {
            await sp.GetRequiredService<ForgivenessBatchService>().ReverseLoanAsync(row, version, "no permission", false);
            return 0;
        }));

        var reverser = await UserWithAsync(CanReverseForgiveness); // no right to reverse payments: not needed from a batch
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => fixture.AsUser(reverser, async (sp, _) =>
        {
            await sp.GetRequiredService<ForgivenessBatchService>().ReverseLoanAsync(row, version, "  ", false); // a reason is required
            return 0;
        }));
        await fixture.AsUser(reverser, async (sp, _) =>
        {
            await sp.GetRequiredService<ForgivenessBatchService>().ReverseLoanAsync(row, version, "Approved by the director", false);
            return 0;
        });
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(1000m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A)).PrincipalBalance);
            Assert.Equal(reverser, (await db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == s.A)).UpdatedByUserId);
            return 0;
        });
    }

    [Fact]
    public async Task A_batchs_forgiveness_is_reversed_from_the_batch_not_the_Payments_page()
    {
        var s = await SetUpAsync();
        await PostedAsync(s, 100m);
        var both = await UserWithAsync(CanReverseForgiveness, CanReversePayments);
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == s.A));
        var ex = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => fixture.AsUser(both, async (sp, _) =>
        {
            await sp.GetRequiredService<Sls.Application.Servicing.PaymentService>().ReverseAsync(payment.PaymentId, payment.RowVersion);
            return 0;
        }));
        Assert.Contains("Reverse it on the Forgiveness Batches page", ex.Message);
    }

    [Fact]
    public async Task A_forgiveness_posted_by_hand_is_reversed_on_the_Payments_page_with_both_permissions()
    {
        var s = await SetUpAsync();
        var loan = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A));
        var paymentId = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<Sls.Application.Servicing.PaymentService>()
            .PostAsync(s.A, loan.RowVersion, 50m, Today, PaymentSources.Other, s.PayCode));
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId));
        Assert.True(payment.IsForgiveness);

        var paymentsOnly = await UserWithAsync(CanReversePayments);
        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() => fixture.AsUser(paymentsOnly, async (sp, _) =>
        {
            await sp.GetRequiredService<Sls.Application.Servicing.PaymentService>().ReverseAsync(paymentId, payment.RowVersion, ReversalReasons.Error);
            return 0;
        }));
        var both = await UserWithAsync(CanReverseForgiveness, CanReversePayments);
        // "Returned" makes no sense for a forgiveness: no money was paid.
        await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => fixture.AsUser(both, async (sp, _) =>
        {
            await sp.GetRequiredService<Sls.Application.Servicing.PaymentService>().ReverseAsync(paymentId, payment.RowVersion, ReversalReasons.Returned);
            return 0;
        }));
        await fixture.AsUser(both, async (sp, _) =>
        {
            await sp.GetRequiredService<Sls.Application.Servicing.PaymentService>().ReverseAsync(paymentId, payment.RowVersion, ReversalReasons.Error);
            return 0;
        });
        await fixture.AsUser(System, async (_, db) =>
        {
            Assert.Equal(1000m, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == s.A)).PrincipalBalance);
            return 0;
        });
    }
}
