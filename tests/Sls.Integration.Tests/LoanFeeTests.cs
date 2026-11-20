using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// Returned payment and skip tracing fees (R-86 – R-88, Q-137 – Q-139), step 1: the program's settings, charging a skip tracing fee, its refusals and waivers.
/// Uses the loan and helpers of <see cref="DefermentServiceTests"/>.
/// </summary>
public partial class DefermentServiceTests
{
    private Task SetFeesAsync(Setup s, bool skipOn, decimal amount = 25m, decimal? maximum = null) => fixture.AsUser(System, async db =>
    {
        var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == s.ProgramCode);
        (program.SkipTraceFeeEnabled, program.SkipTraceFeeAmount, program.SkipTraceFeeMaximum) = (skipOn, amount, maximum);
        await db.SaveChangesAsync();
    });

    private Task<int> FeeStaffAsync(bool charge = true, bool waive = true) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"fees-{Guid.NewGuid():N}@example.test", DisplayName = "Fee test" };
        user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanFee))!.Fields
            .Where(f => f.Field == FieldCatalog.CreateField ? charge : f.Field != nameof(LoanFee.WaivedAmount) || waive)
            .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> AsFees<T>(int user, Func<LoanFeeService, Task<T>> call) => fixture.AsUser(user, (sp, _) => call(sp.GetRequiredService<LoanFeeService>()));

    [Fact]
    public async Task A_skip_tracing_fee_needs_a_note_the_program_setting_and_the_permission_and_lands_on_its_own_balance()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var staff = await FeeStaffAsync();

        // Switched off by default.
        var off = await AsFees(staff, f => f.GetAsync(loanId));
        Assert.NotNull(off.SkipTraceRefusal);
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; }));

        await SetFeesAsync(s, skipOn: true, amount: 20m, maximum: 20m);
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "  "); return 0; })); // a note is required
        var noCharge = await FeeStaffAsync(charge: false);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsFees(noCharge, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; }));

        var before = await LoanAsync(loanId);
        await AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned from both addresses"); return 0; });
        await AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Phone disconnected"); return 0; }); // a later effort can be charged again

        var loan = await LoanAsync(loanId);
        Assert.Equal(40m, loan.SkipTraceFeeAssessed);
        Assert.Equal((before.LateFeeAssessed, 0m), (loan.LateFeeAssessed, loan.ReturnedFeeAssessed)); // the other balances are untouched
        var summary = await AsFees(staff, f => f.GetAsync(loanId));
        Assert.Equal(40m, summary.SkipTraceBalance);
        Assert.Equal(2, summary.Fees.Count);
        Assert.All(summary.Fees, l => Assert.Equal(20m, l.Amount));

        var journal = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().Where(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.Fee).ToListAsync());
        Assert.Equal(2, journal.Count);
        Assert.All(journal, t => Assert.Equal((20m, 0m, 0m, 0m, 0m), (t.SkipTraceFeeChange, t.ReturnedFeeChange, t.LateFeeChange, t.PrincipalChange, t.InterestChange)));
        Assert.All(journal, t => Assert.NotNull(t.LoanFeeId));
        Assert.Equal(2, (await EventsAsync(loanId)).Count(e => e.EventType == LoanEventTypes.FeeCharged));
    }

    [Fact]
    public async Task A_skip_tracing_fee_is_refused_for_an_scra_benefit_an_identity_theft_claim_and_a_paid_off_loan()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        await SetFeesAsync(s, skipOn: true);
        var staff = await FeeStaffAsync();

        // SCRA benefit in effect today.
        var benefit = await fixture.AsUser(System, async (_, db) =>
        {
            var b = new LoanScraBenefit { LoanId = loanId, StartDate = Today.AddDays(-5), RequestedDate = Today.AddDays(-5) };
            db.LoanScraBenefits.Add(b);
            await db.SaveChangesAsync();
            return b.LoanScraBenefitId;
        });
        Assert.Contains("SCRA", (await AsFees(staff, f => f.GetAsync(loanId))).SkipTraceRefusal);
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; }));
        await fixture.AsUser(System, async db => { (await db.LoanScraBenefits.SingleAsync(b => b.LoanScraBenefitId == benefit)).IsCancelled = true; await db.SaveChangesAsync(); });
        Assert.Null((await AsFees(staff, f => f.GetAsync(loanId))).SkipTraceRefusal);

        // Identity theft claim covering the loan.
        await fixture.AsUser(System, async db =>
        {
            var party = await db.LoanParties.Include(p => p.Person).FirstAsync(p => p.LoanId == loanId && p.Role == PartyRoles.Borrower);
            party.IdentityTheftAffected = true;
            party.Person.IdentityTheftStatus = IdentityTheftStatuses.Claimed;
            await db.SaveChangesAsync();
        });
        Assert.Contains("identity theft", (await AsFees(staff, f => f.GetAsync(loanId))).SkipTraceRefusal);
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; }));
        Assert.Equal(0m, (await LoanAsync(loanId)).SkipTraceFeeAssessed);
    }

    [Fact]
    public async Task Waiving_part_of_a_fee_lowers_only_its_own_balance_needs_the_permission_and_a_reason()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        await SetFeesAsync(s, skipOn: true, amount: 30m);
        var staff = await FeeStaffAsync();
        await AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; });
        var fee = (await AsFees(staff, f => f.GetAsync(loanId))).Fees.Single();

        var noWaive = await FeeStaffAsync(waive: false);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsFees(noWaive, async f => { await f.WaiveAsync(fee.LoanFeeId, fee.RowVersion, 10m, "Borrower called"); return 0; }));
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.WaiveAsync(fee.LoanFeeId, fee.RowVersion, 10m, " "); return 0; }));
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(staff, async f => { await f.WaiveAsync(fee.LoanFeeId, fee.RowVersion, 31m, "Too much"); return 0; }));

        await AsFees(staff, async f => { await f.WaiveAsync(fee.LoanFeeId, fee.RowVersion, 10m, "Borrower called"); return 0; });
        var loan = await LoanAsync(loanId);
        Assert.Equal((30m, 10m, 0m), (loan.SkipTraceFeeAssessed, loan.SkipTraceFeeWaived, loan.ReturnedFeeWaived));
        var after = await AsFees(staff, f => f.GetAsync(loanId));
        Assert.Equal(20m, after.SkipTraceBalance);
        Assert.Equal(20m, after.Fees.Single().Waivable);
        Assert.Contains(await EventsAsync(loanId), e => e.EventType == LoanEventTypes.FeeWaived);
        var waive = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().SingleAsync(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.FeeWaive && t.LoanFeeId != null));
        Assert.Equal(-10m, waive.SkipTraceFeeChange);
    }

    private Task<int> UndoStaffAsync() => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"undo-{Guid.NewGuid():N}@example.test", DisplayName = "Undo test" };
        user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanFeeWaiver))!.Fields
            .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    [Fact]
    public async Task Undoing_a_fee_waiver_brings_the_fee_back_once_and_needs_its_own_permission_and_a_reason()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        await SetFeesAsync(s, skipOn: true, amount: 30m);
        var staff = await FeeStaffAsync();
        await AsFees(staff, async f => { await f.ChargeSkipTraceAsync(loanId, "Mail returned"); return 0; });
        var fee = (await AsFees(staff, f => f.GetAsync(loanId))).Fees.Single();
        await AsFees(staff, async f => { await f.WaiveAsync(fee.LoanFeeId, fee.RowVersion, 10m, "Borrower called"); return 0; });
        var waiver = (await AsFees(staff, f => f.GetAsync(loanId))).Fees.Single().Waivers.Single();
        Assert.False(waiver.IsReversed);

        // Waiving doesn't give the right to undo.
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsFees(staff, async f => { await f.ReverseAsync(waiver.WaiverId, waiver.RowVersion, "Mistake"); return 0; }));
        var undoer = await UndoStaffAsync();
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(undoer, async f => { await f.ReverseAsync(waiver.WaiverId, waiver.RowVersion, " "); return 0; }));

        await AsFees(undoer, async f => { await f.ReverseAsync(waiver.WaiverId, waiver.RowVersion, "Waived the wrong loan"); return 0; });
        var loan = await LoanAsync(loanId);
        Assert.Equal((30m, 0m), (loan.SkipTraceFeeAssessed, loan.SkipTraceFeeWaived));
        var after = await AsFees(staff, f => f.GetAsync(loanId));
        Assert.Equal(30m, after.SkipTraceBalance);
        Assert.Equal(30m, after.Fees.Single().Waivable);
        var line = after.Fees.Single().Waivers.Single();
        Assert.True(line.IsReversed);
        Assert.Equal("Waived the wrong loan", line.ReversalReason);
        var undo = await fixture.AsUser(System, (_, db) => db.LoanTransactions.AsNoTracking().SingleAsync(t => t.LoanId == loanId && t.TransactionType == TransactionTypes.FeeWaive && t.Note!.StartsWith("Waiver undone")));
        Assert.Equal(10m, undo.SkipTraceFeeChange);
        Assert.Contains(await EventsAsync(loanId), e => e.EventType == LoanEventTypes.FeeCharged && e.Summary.Contains("waiver undone"));

        // Once only; and the fee can be waived again.
        await Assert.ThrowsAsync<ValidationException>(() => AsFees(undoer, async f => { await f.ReverseAsync(waiver.WaiverId, line.RowVersion, "Again"); return 0; }));
        await AsFees(staff, async f => { await f.WaiveAsync(fee.LoanFeeId, after.Fees.Single().RowVersion, 30m, "Hardship"); return 0; });
        Assert.Equal(0m, (await AsFees(staff, f => f.GetAsync(loanId))).SkipTraceBalance);
    }

    [Fact]
    public async Task A_program_cannot_have_a_fee_maximum_below_the_fee_or_a_fee_switched_on_without_an_amount()
    {
        var s = await NewProgramAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => SetFeesAsync(s, skipOn: false, amount: 30m, maximum: 10m)); // the database check
        await SetFeesAsync(s, skipOn: false, amount: 30m, maximum: 40m);
        Assert.Equal(30m, LoanFeeService.AmountFor(LoanFeeTypes.SkipTrace, new LoanProgram { SkipTraceFeeEnabled = true, SkipTraceFeeAmount = 30m, SkipTraceFeeMaximum = 40m }));
        Assert.Equal(0m, LoanFeeService.AmountFor(LoanFeeTypes.SkipTrace, new LoanProgram { SkipTraceFeeEnabled = false, SkipTraceFeeAmount = 30m }));
        Assert.Equal(12m, LoanFeeService.AmountFor(LoanFeeTypes.Returned, new LoanProgram { ReturnedPaymentFeeEnabled = true, ReturnedPaymentFeeAmount = 15m, ReturnedPaymentFeeMaximum = 12m }));
    }
}
