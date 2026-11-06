using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Billing groups and group payments (Q-96, docs/02-data-model.md "BillingGroup"). One borrower's loans at one lender
/// (5% fixed, interest from 2026-10-01, so the first due date is Nov 1), loaded through the real loan load.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class BillingGroupTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static readonly DateOnly Oct15 = new(2026, 10, 15);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private sealed class Borrower
    {
        public required string LenderCode { get; init; }
        public required string TypeCode { get; init; }
        public required string Ssn { get; init; }
        public required string LastName { get; init; }
    }

    /// <summary>A lender (ACH discount 0.25%) and program, and a borrower to load loans for.</summary>
    private async Task<Borrower> NewBorrowerAsync()
    {
        var b = new Borrower { LenderCode = NewCode(), TypeCode = NewCode(), Ssn = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(), LastName = "Group" + NewCode()[..5] };
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender { LenderCode = b.LenderCode, LenderName = "Group test", AchRateDiscount = 0.25m };
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = b.TypeCode, LoanProgramName = "Group test", Lender = lender, MinimumPaymentAmount = 10m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, ZeroRateAllowed = true,
                DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            });
            await db.SaveChangesAsync();
        });
        return b;
    }

    /// <summary>Loads one loan for the borrower; interest from <paramref name="interestStart"/> (first due date 30 days later, or the 1st).</summary>
    private async Task<int> LoadLoanAsync(Borrower b, decimal principal, decimal payment, int payments = 12, DateOnly? interestStart = null, string? lenderCode = null, string? typeCode = null)
    {
        var sourceId = "GRP-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Group " + NewCode(), "GRP"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "GRP",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode ?? b.LenderCode, LoanTypeCode = typeCode ?? b.TypeCode, LoanOpenDate = new(2026, 10, 1),
                        OriginalPrincipalAmount = principal, PrincipalBalance = principal, InterestStartDate = interestStart ?? new(2026, 10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = payments },
                        Borrower = new()
                        {
                            FirstName = "Gail", LastName = b.LastName, DateOfBirth = new(1998, 2, 3), Ssn = b.Ssn,
                            Addresses = [new() { Line1 = "2 Second St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        return await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync());
    }

    private Task<T> Groups<T>(Func<BillingGroupService, Task<T>> action) =>
        fixture.AsUser(System, (sp, _) => action(sp.GetRequiredService<BillingGroupService>()));

    private Task Groups(Func<BillingGroupService, Task> action) => Groups(async g => { await action(g); return 0; });

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task<List<Payment>> PiecesAsync(int groupPaymentId) => fixture.AsUser(System, (_, db) =>
        db.Payments.AsNoTracking().Where(p => p.GroupPaymentId == groupPaymentId).OrderBy(p => p.LoanId).ToListAsync());

    private async Task<(int GroupId, int A, int B)> GroupOfTwoAsync(decimal bPrincipal = 500m, decimal bPayment = 50m, int bPayments = 12)
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var b = await LoadLoanAsync(borrower, bPrincipal, bPayment, bPayments);
        var groupId = await Groups(g => g.CreateAsync(a, "Test group"));
        await Groups(g => g.AddLoanAsync(groupId, b));
        return (groupId, a, b);
    }

    [Fact]
    public async Task Starting_a_group_records_the_groups_real_id_in_the_loans_history()
    {
        var (groupId, a, _) = await GroupOfTwoAsync();
        // The group and the loan's link to it are saved together; the history must not show the temporary key.
        var logged = await fixture.AsUser(System, (_, db) => db.AuditLogs.AsNoTracking()
            .Where(l => l.TableName == "Loans" && l.RecordKey == a.ToString() && l.FieldName == nameof(Loan.BillingGroupId))
            .Select(l => l.NewValue).ToListAsync());
        Assert.Contains(groupId.ToString(), logged);
        Assert.DoesNotContain(logged, v => v != null && v.StartsWith('-'));
    }

    [Fact]
    public async Task A_group_payment_is_split_by_scheduled_payment_and_reversed_as_a_whole()
    {
        var (groupId, a, b) = await GroupOfTwoAsync();
        var detail = (await Groups(g => g.GetAsync(groupId)))!;
        Assert.Equal([(a, 100m), (b, 50m)], detail.Loans.Select(l => (l.LoanId, l.ScheduledPayment)));

        // $100 split 2:1; the leftover cent goes to A, the larger scheduled payment.
        var preview = await Groups(g => g.PreviewPaymentAsync(groupId, 100m, Oct15, null));
        Assert.Equal([66.67m, 33.33m], preview.Select(p => p.Amount));

        var groupPaymentId = await Groups(g => g.PostPaymentAsync(groupId, 100m, Oct15, PaymentSources.Check, null));
        var pieces = await PiecesAsync(groupPaymentId);
        Assert.Equal([(a, 66.67m), (b, 33.33m)], pieces.Select(p => (p.LoanId, p.TotalAmount)));
        Assert.Equal(preview.Select(p => (p.Interest, p.Principal)), pieces.Select(p => (p.InterestAmount, p.PrincipalAmount)));
        Assert.Equal(1000m - pieces[0].PrincipalAmount, (await GetLoanAsync(a)).PrincipalBalance);

        // One piece can't be reversed on its own.
        var alone = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, async (sp, _) =>
            { await sp.GetRequiredService<PaymentService>().ReverseAsync(pieces[0].PaymentId, pieces[0].RowVersion); return 0; }));
        Assert.Contains("whole group payment", alone.Message);

        var row = await fixture.AsUser(System, (_, db) => db.GroupPayments.AsNoTracking().SingleAsync(g => g.GroupPaymentId == groupPaymentId));
        await Groups(g => g.ReversePaymentAsync(groupPaymentId, row.RowVersion));
        Assert.All(await PiecesAsync(groupPaymentId), p => Assert.True(p.IsReversed));
        Assert.Equal((1000m, 500m), ((await GetLoanAsync(a)).PrincipalBalance, (await GetLoanAsync(b)).PrincipalBalance));
        var journal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking()
            .Where(t => (t.LoanId == a || t.LoanId == b) && t.TransactionType == TransactionTypes.Reversal).CountAsync());
        Assert.Equal(2, journal);
    }

    [Fact]
    public async Task A_share_over_a_loans_payoff_pays_it_off_and_the_rest_goes_to_the_other_loan()
    {
        // B owes $20 plus a few cents of interest; its $50 share of $150 is more than that.
        var (groupId, a, b) = await GroupOfTwoAsync(bPrincipal: 20m, bPayment: 20m, bPayments: 2);
        var payoffB = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PayoffAsync(b, Oct15));
        var payoffA = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PayoffAsync(a, Oct15));

        var tooMuch = await Assert.ThrowsAsync<ValidationException>(() => Groups(g => g.PostPaymentAsync(groupId, payoffA + payoffB + 0.01m, Oct15, PaymentSources.Check, null)));
        Assert.Contains("more than the", tooMuch.Message);

        var id = await Groups(g => g.PostPaymentAsync(groupId, 150m, Oct15, PaymentSources.Check, null));
        Assert.Equal([150m - payoffB, payoffB], (await PiecesAsync(id)).Select(p => p.TotalAmount));
        Assert.Equal(LoanStatuses.PaidOff, (await GetLoanAsync(b)).LoanStatus);
        // A paid-off loan drops out of the group's split; the next payment all goes to A.
        var next = await Groups(g => g.PreviewPaymentAsync(groupId, 40m, Oct15, null));
        Assert.Equal([(a, 40m)], next.Select(p => (p.LoanId, p.Amount)));
    }

    [Fact]
    public async Task Only_the_borrowers_loans_at_the_same_lender_and_due_day_can_join()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var otherDay = await LoadLoanAsync(borrower, 1000m, 100m, interestStart: new(2026, 10, 10)); // first due Nov 9
        var other = await NewBorrowerAsync();
        var otherLender = await LoadLoanAsync(borrower, 1000m, 100m, lenderCode: other.LenderCode, typeCode: other.TypeCode);
        var someoneElse = await LoadLoanAsync(other, 1000m, 100m, lenderCode: borrower.LenderCode, typeCode: borrower.TypeCode);
        var groupId = await Groups(g => g.CreateAsync(a, null));

        async Task<string> Refused(int loanId) => (await Assert.ThrowsAsync<ValidationException>(() => Groups(g => g.AddLoanAsync(groupId, loanId)))).Message;
        Assert.Contains("due on day 9", await Refused(otherDay));
        Assert.Contains("different lender", await Refused(otherLender));
        Assert.Contains("isn't this loan's borrower", await Refused(someoneElse));
        Assert.Contains("already in this group", await Refused(a));

        // The page lists the borrower's other loans at the lender, with the reason each can't join.
        var candidates = (await Groups(g => g.GetAsync(groupId)))!.Candidates;
        Assert.Contains(candidates, c => c.LoanId == otherDay && c.Problems.Any(p => p.Contains("due on day 9")));
        Assert.DoesNotContain(candidates, c => c.LoanId == otherLender);
    }

    [Fact]
    public async Task A_group_on_ach_puts_every_loan_on_ach_with_its_discount_and_loans_cant_change_it_alone()
    {
        var (groupId, a, b) = await GroupOfTwoAsync();
        var group = await fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == groupId));
        await Groups(g => g.SignUpAchAsync(groupId, group.RowVersion, "021000021", "123456789"));
        foreach (var id in new[] { a, b })
        {
            var loan = await GetLoanAsync(id);
            Assert.Equal((PaymentMethods.Ach, "021000021", 4.75m, 0.25m), (loan.PaymentMethod, loan.AchRoutingNumber, loan.CurrentInterestRate, loan.AchRateDiscountApplied));
        }

        // A grouped loan can't sign up or leave on its own.
        var loanA = await GetLoanAsync(a);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, async (sp, _) =>
            { await sp.GetRequiredService<LoanService>().LeaveAchAsync(a, loanA.RowVersion); return 0; }));
        Assert.Contains("billing group", ex.Message);

        // A new loan joining the ACH group goes on ACH too; leaving keeps what it had.
        group = await fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == groupId));
        var masked = await Groups(async g => g.MaskedAchAccountNumber((await g.GetAsync(groupId))!.Group));
        Assert.EndsWith("6789", masked);
        await Groups(g => g.RemoveLoanAsync(groupId, b));
        Assert.Equal((PaymentMethods.Ach, (int?)null), ((await GetLoanAsync(b)).PaymentMethod, (await GetLoanAsync(b)).BillingGroupId));

        await Groups(g => g.LeaveAchAsync(groupId, group.RowVersion));
        var back = await GetLoanAsync(a);
        Assert.Equal((PaymentMethods.PaperBill, 5m, 0m), (back.PaymentMethod, back.CurrentInterestRate, back.AchRateDiscountApplied));
    }

    [Fact]
    public async Task Terms_that_move_a_grouped_loans_due_day_are_refused()
    {
        var (_, a, _) = await GroupOfTwoAsync();
        var loan = await GetLoanAsync(a);
        var term = new PaymentTerm { LoanId = a, ExpectedPaymentAmount = 100m, NumberOfPayments = 12, EffectiveDate = new(2026, 10, 15), FirstPaymentDueDate = new(2026, 12, 15) };
        var ex = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentTermService>().SaveAsync(term, loan.RowVersion)));
        Assert.Contains("billing group", ex.Message);
        Assert.Contains("day 15", ex.Message);
    }
}
