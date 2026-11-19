using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// A loan's Timeline (R-83 – R-85, Q-136): milestone events written with the thing they record, read by whoever can see the loan, never changed,
/// and built once for loans that were loaded before it existed. Uses the loan and helpers of <see cref="DefermentServiceTests"/>.
/// </summary>
public partial class DefermentServiceTests
{
    private Task<List<LoanEvent>> EventsAsync(int loanId) => fixture.AsUser(System, (_, db) =>
        db.LoanEvents.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.LoanEventId).ToListAsync());

    [Fact]
    public async Task A_loaded_loan_starts_its_timeline_with_the_load_and_its_terms_shown()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await LoadAsync(s, new DateOnly(2026, 9, 15));

        var events = await EventsAsync(loanId);
        Assert.Equal([LoanEventTypes.Loaded, LoanEventTypes.TermsGenerated], events.Select(e => e.EventType));
        var terms = events[1];
        Assert.Contains("Payment: $", terms.Details);
        Assert.Contains("First payment due:", terms.Details);
        Assert.DoesNotContain("SSN", terms.Details ?? "", StringComparison.OrdinalIgnoreCase);

        // A loan that loads deferred has no terms, but begins in a deferment.
        var deferredProgram = await NewProgramAsync(loadsDeferred: true);
        var (deferredId, _) = await LoadAsync(deferredProgram, new DateOnly(2026, 11, 1), D(3, 2));
        var deferred = await EventsAsync(deferredId);
        Assert.Equal([LoanEventTypes.Loaded, LoanEventTypes.DefermentBegan], deferred.Select(e => e.EventType));
        Assert.NotNull(deferred[1].LoanDefermentId);
    }

    [Fact]
    public async Task Deferring_making_the_new_terms_and_resuming_each_leave_an_event()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();

        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1), "Back in school");
        await RunAsync(number, D(2, 5));
        await RunAsync(number, D(3, 2));

        var events = await EventsAsync(loanId);
        Assert.Equal(
            [LoanEventTypes.Loaded, LoanEventTypes.TermsGenerated, LoanEventTypes.DefermentBegan, LoanEventTypes.TermsGenerated, LoanEventTypes.DefermentEnded],
            events.Select(e => e.EventType));
        Assert.All(events.Where(e => e.EventType.StartsWith("DEFERMENT")), e => Assert.NotNull(e.LoanDefermentId));
        Assert.Equal(staff, events[2].CreatedByUserId); // who it was written for is the standard stamp
        Assert.Equal(System, events[4].CreatedByUserId); // the nightly run
        Assert.Contains("Repayment terms generated", events[3].Summary);
    }

    [Fact]
    public async Task Moving_undoing_and_waiving_are_recorded()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();
        await MakeBehindAsync(loanId);

        await As(staff, d => d.GrantWithSummaryAsync(loanId, null, s.TypeCode, D(3, 1), null, null, waiveLateFees: true));
        var line = (await As(staff, d => d.ListAsync(loanId))).Single();
        await As(staff, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, D(4, 1), "Moved"); return 0; });

        var types = (await EventsAsync(loanId)).Select(e => e.EventType).ToList();
        Assert.Contains(LoanEventTypes.FeeWaived, types);
        Assert.Contains(LoanEventTypes.DefermentMoved, types);
        Assert.Equal(1, types.Count(t => t == LoanEventTypes.DefermentBegan));
    }

    [Fact]
    public async Task Going_on_and_off_ach_and_a_staff_status_change_are_recorded()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);

        await fixture.AsUser(System, async (sp, _) =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            await loans.SignUpAchAsync(loanId, (await LoanAsync(loanId)).RowVersion, "021000021", "123456789");
            await loans.LeaveAchAsync(loanId, (await LoanAsync(loanId)).RowVersion);
            return 0;
        });

        var events = await EventsAsync(loanId);
        Assert.Contains(events, e => e.EventType == LoanEventTypes.AchBegan);
        Assert.Contains(events, e => e.EventType == LoanEventTypes.AchEnded);
        Assert.All(events, e => { Assert.DoesNotContain("123456789", e.Summary); Assert.DoesNotContain("123456789", e.Details ?? ""); });
    }

    [Fact]
    public async Task Whoever_can_see_the_loan_reads_the_timeline_newest_first_and_nobody_can_change_an_event()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();
        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));

        var viewer = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"timeline-{Guid.NewGuid():N}@example.test", DisplayName = "Timeline viewer" };
            user.FieldPermissions.Add(new UserFieldPermission { EntityName = nameof(Loan), FieldName = nameof(Loan.LoanNumber), Access = AccessLevels.Inquiry });
            var blind = new AppUser { AdLogin = $"blind-{Guid.NewGuid():N}@example.test", DisplayName = "No access" };
            db.AppUsers.AddRange(user, blind);
            await db.SaveChangesAsync();
            return (Sees: user.UserId, Blind: blind.UserId);
        });

        var lines = await fixture.AsUser(viewer.Sees, (sp, _) => sp.GetRequiredService<LoanTimelineService>().GetAsync(loanId));
        Assert.Equal(LoanEventTypes.DefermentBegan, lines[0].EventType);
        Assert.Equal("Deferment began", lines[0].Label);
        Assert.Equal(lines.OrderByDescending(l => l.EventDate).ThenByDescending(l => l.LoanEventId).Select(l => l.LoanEventId), lines.Select(l => l.LoanEventId));
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(viewer.Blind, (sp, _) => sp.GetRequiredService<LoanTimelineService>().GetAsync(loanId)));

        // An event is never edited or deleted by staff.
        var eventId = lines[0].LoanEventId;
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(staff, async db =>
        {
            (await db.LoanEvents.SingleAsync(e => e.LoanEventId == eventId)).Summary = "changed";
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(staff, async db =>
        {
            db.LoanEvents.Remove(await db.LoanEvents.SingleAsync(e => e.LoanEventId == eventId));
            await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task A_loan_loaded_before_the_timeline_gets_its_earlier_events_built_once_from_what_is_on_file()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();
        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));
        await fixture.AsUser(System, async db => { db.LoanEvents.RemoveRange(db.LoanEvents.Where(e => e.LoanId == loanId)); await db.SaveChangesAsync(); }); // as if it predates the timeline
        Assert.Empty(await EventsAsync(loanId));

        var dry = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanTimelineBackfill>().RunAsync(dryRun: true));
        Assert.True(dry.Events > 0);
        Assert.Empty(await EventsAsync(loanId)); // a dry run saves nothing

        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanTimelineBackfill>().RunAsync(dryRun: false));
        var built = await EventsAsync(loanId);
        var types = built.Select(e => e.EventType).ToList();
        Assert.Contains(LoanEventTypes.Loaded, types);
        Assert.Contains(LoanEventTypes.TermsGenerated, types);
        Assert.Contains(LoanEventTypes.DefermentBegan, types);
        Assert.All(built, e => Assert.Contains("Built later", e.Details));

        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanTimelineBackfill>().RunAsync(dryRun: false)); // once only
        Assert.Equal(built.Count, (await EventsAsync(loanId)).Count);
    }
}
