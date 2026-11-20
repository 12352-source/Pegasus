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
    public async Task Reversing_a_group_payment_as_returned_records_the_reason_and_charges_one_fee_on_the_loan_with_the_biggest_piece()
    {
        var (groupId, a, b) = await GroupOfTwoAsync();
        var typeCode = await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.LoanId == a).Select(l => l.LoanTypeCode).SingleAsync());
        await fixture.AsUser(System, async db =>
        {
            var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == typeCode);
            (program.ReturnedPaymentFeeEnabled, program.ReturnedPaymentFeeAmount) = (true, 15m);
            await db.SaveChangesAsync();
        });
        var groupPaymentId = await Groups(g => g.PostPaymentAsync(groupId, 100m, Oct15, PaymentSources.Check, null));
        var row = await fixture.AsUser(System, (_, db) => db.GroupPayments.AsNoTracking().SingleAsync(g => g.GroupPaymentId == groupPaymentId));

        // The fee goes to loan A (piece $66.67 against B's $33.33).
        var offer = await Groups(g => g.ReturnedFeeOfferAsync(groupPaymentId));
        Assert.Equal(15m, offer.Fee);
        Assert.Equal(await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.LoanId == a).Select(l => l.LoanNumber).SingleAsync()), offer.LoanNumber);

        // The fee only goes with the reason Returned.
        await Assert.ThrowsAsync<ValidationException>(() => Groups(g => g.ReversePaymentAsync(groupPaymentId, row.RowVersion, ReversalReasons.Error, chargeReturnedFee: true)));
        await Groups(g => g.ReversePaymentAsync(groupPaymentId, row.RowVersion, ReversalReasons.Returned, chargeReturnedFee: true));

        var pieces = await PiecesAsync(groupPaymentId);
        Assert.All(pieces, p => Assert.Equal((true, ReversalReasons.Returned), (p.IsReversed, p.ReversalReason)));
        var fees = await fixture.AsUser(System, (_, db) => db.LoanFees.AsNoTracking().Where(f => f.LoanId == a || f.LoanId == b).ToListAsync());
        var fee = Assert.Single(fees);
        Assert.Equal((a, 15m, pieces[0].PaymentId), (fee.LoanId, fee.Amount, fee.PaymentId));
        Assert.Equal((15m, 0m), ((await GetLoanAsync(a)).ReturnedFeeAssessed, (await GetLoanAsync(b)).ReturnedFeeAssessed));
    }

    [Fact]
    public async Task Reversing_a_group_payment_without_a_reason_is_recorded_as_other_and_a_program_without_the_fee_refuses_it()
    {
        var (groupId, a, _) = await GroupOfTwoAsync();
        var groupPaymentId = await Groups(g => g.PostPaymentAsync(groupId, 100m, Oct15, PaymentSources.Check, null));
        var row = await fixture.AsUser(System, (_, db) => db.GroupPayments.AsNoTracking().SingleAsync(g => g.GroupPaymentId == groupPaymentId));
        Assert.Equal(0m, (await Groups(g => g.ReturnedFeeOfferAsync(groupPaymentId))).Fee);
        var refused = await Assert.ThrowsAsync<ValidationException>(() => Groups(g => g.ReversePaymentAsync(groupPaymentId, row.RowVersion, ReversalReasons.Returned, chargeReturnedFee: true)));
        Assert.Contains("doesn't charge a returned payment fee", refused.Message);

        await Groups(g => g.ReversePaymentAsync(groupPaymentId, row.RowVersion));
        Assert.All(await PiecesAsync(groupPaymentId), p => Assert.Equal(ReversalReasons.Other, p.ReversalReason));
        Assert.Equal(0m, (await GetLoanAsync(a)).ReturnedFeeAssessed);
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
        var groupId = (await GetLoanAsync(a)).BillingGroupId!.Value; // loaded into group 50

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
        var alone = await Groups(g => g.RemoveLoanAsync(groupId, b)); // moved to a group of its own
        var movedB = await GetLoanAsync(b);
        Assert.Equal((PaymentMethods.Ach, alone), (movedB.PaymentMethod, movedB.BillingGroupId));
        Assert.NotEqual(groupId, alone);

        await Groups(g => g.LeaveAchAsync(groupId, group.RowVersion));
        var back = await GetLoanAsync(a);
        Assert.Equal((PaymentMethods.PaperBill, 5m, 0m), (back.PaymentMethod, back.CurrentInterestRate, back.AchRateDiscountApplied));
    }

    private Task<byte> GroupNumberAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.LoanId == loanId).Select(l => l.BillingGroup!.GroupNumber).SingleAsync());

    [Fact]
    public async Task A_loaded_loan_joins_the_lowest_group_it_fits_or_starts_the_next_number()
    {
        var borrower = await NewBorrowerAsync();
        var first = await LoadLoanAsync(borrower, 1000m, 100m);
        var sameDay = await LoadLoanAsync(borrower, 500m, 50m);                                  // same lender and due day: group 50 too
        var otherDay = await LoadLoanAsync(borrower, 1000m, 100m, interestStart: new(2026, 10, 10)); // due on the 9th: group 51
        var other = await NewBorrowerAsync();
        var otherLender = await LoadLoanAsync(borrower, 1000m, 100m, lenderCode: other.LenderCode, typeCode: other.TypeCode); // group 52
        var secondOtherDay = await LoadLoanAsync(borrower, 700m, 70m, interestStart: new(2026, 10, 10)); // joins 51
        var someoneElse = await LoadLoanAsync(other, 1000m, 100m);                                // another borrower starts at 50

        var numbers = new List<byte>();
        foreach (var id in new[] { first, sameDay, otherDay, otherLender, secondOtherDay, someoneElse }) numbers.Add(await GroupNumberAsync(id));
        Assert.Equal<byte>([50, 50, 51, 52, 51, 50], numbers);
        Assert.Equal((await GetLoanAsync(first)).BillingGroupId, (await GetLoanAsync(sameDay)).BillingGroupId);
    }

    [Fact]
    public async Task A_new_loan_never_joins_a_group_on_ach_by_itself()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var groupId = (await GetLoanAsync(a)).BillingGroupId!.Value;
        var group = await fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == groupId));
        await Groups(g => g.SignUpAchAsync(groupId, group.RowVersion, "021000021", "123456789"));

        var b = await LoadLoanAsync(borrower, 500m, 50m); // on paper: joining would put it on ACH, which staff do on purpose
        var loanB = await GetLoanAsync(b);
        Assert.Equal((PaymentMethods.PaperBill, (byte)51), (loanB.PaymentMethod, await GroupNumberAsync(b)));
        Assert.NotEqual(groupId, loanB.BillingGroupId);

        // Staff move it in on purpose: it goes on ACH with the group's bank account, and the empty group it left is removed.
        await Groups(g => g.AddLoanAsync(groupId, b));
        Assert.Equal((PaymentMethods.Ach, groupId), ((await GetLoanAsync(b)).PaymentMethod, (await GetLoanAsync(b)).BillingGroupId));
        var left = await fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().Where(g => g.PersonId == group.PersonId).Select(g => g.GroupNumber).ToListAsync());
        Assert.Equal<byte>([50], left);
    }

    [Fact]
    public async Task A_loan_alone_in_its_group_cannot_start_another_and_a_shared_one_can()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => Groups(g => g.CreateAsync(a, null)));
        Assert.Contains("already alone in billing group 50", ex.Message);

        var b = await LoadLoanAsync(borrower, 500m, 50m); // joins 50
        var newGroup = await Groups(g => g.CreateAsync(b, "On its own"));
        Assert.Equal((byte)51, await GroupNumberAsync(b));
        Assert.Equal(newGroup, (await GetLoanAsync(b)).BillingGroupId);
        Assert.Equal((byte)50, await GroupNumberAsync(a));
    }

    [Fact]
    public async Task A_loan_alone_in_its_group_changes_its_own_ach_and_due_day_and_the_group_follows()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var groupId = (await GetLoanAsync(a)).BillingGroupId!.Value;
        Task<BillingGroup> GroupAsync() => fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == groupId));

        var loan = await GetLoanAsync(a);
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<LoanService>().SignUpAchAsync(a, loan.RowVersion, "021000021", "123456789"); return 0; });
        Assert.Equal((PaymentMethods.Ach, "021000021"), ((await GroupAsync()).PaymentMethod, (await GroupAsync()).AchRoutingNumber));

        loan = await GetLoanAsync(a);
        var term = new PaymentTerm { LoanId = a, ExpectedPaymentAmount = 100m, NumberOfPayments = 12, EffectiveDate = new(2026, 10, 15), FirstPaymentDueDate = new(2026, 12, 15) };
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentTermService>().SaveAsync(term, loan.RowVersion)); // not refused
        Assert.Equal((byte)1, (await GroupAsync()).PaymentDueDay);

        // The loan's due day moves to the 15th when its due date reaches the new term; the group's day is its loan's day.
        loan = await GetLoanAsync(a);
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(a, loan.RowVersion, 100m, new(2026, 10, 15), PaymentSources.Check));
        Assert.Equal((byte)15, (await GetLoanAsync(a)).PaymentDueDay);
        Assert.Equal((byte)15, (await Groups(g => g.GetAsync(groupId)))!.Group.PaymentDueDay);
    }

    [Fact]
    public async Task The_billing_job_puts_a_loan_that_has_no_group_in_one()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        await fixture.AsUser(System, db => db.Loans.Where(l => l.LoanId == a).ExecuteUpdateAsync(u => u.SetProperty(l => l.BillingGroupId, (int?)null)));
        Assert.Null((await GetLoanAsync(a)).BillingGroupId);

        var summary = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingGroupAssigner>().AssignAllAsync());
        Assert.True(summary.Assigned >= 1);
        Assert.Empty(summary.Problems);
        Assert.Equal((byte)50, await GroupNumberAsync(a)); // the group it was in is still there and it fits
    }

    [Fact]
    public async Task Payments_find_a_group_by_the_borrowers_account_and_the_group_number()
    {
        var borrower = await NewBorrowerAsync();
        var a = await LoadLoanAsync(borrower, 1000m, 100m);
        var account = await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.LoanId == a).Select(l => l.Parties.Single(p => p.Role == PartyRoles.Borrower).Person.AccountNumber).SingleAsync());
        Assert.Equal((await GetLoanAsync(a)).BillingGroupId, await Groups(g => g.FindGroupIdAsync(account, 50)));
        Assert.Null(await Groups(g => g.FindGroupIdAsync(account, 51)));
        Assert.Contains(await Groups(g => g.SearchAsync(50, account, null)), r => r.GroupNumber == 50);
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
