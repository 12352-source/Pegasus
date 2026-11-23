using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The daily control totals on the ACH Files page (R-115, Q-167 c): per lender and debit date, what was sent, posted and returned, and a check that nothing is left unaccounted for.
/// Uses the helpers of <see cref="AchOriginationTests"/>; the loan's debit is $100 on Fri Oct 30.
/// </summary>
public partial class AchOriginationTests
{
    private async Task<List<AchFileService.AchDailyTotal>> TotalsAsync(Setup s, DateOnly asOf)
    {
        var viewer = await StaffWithAsync(View(nameof(AchFile), nameof(AchFile.AchFileId)));
        var all = await AsStaff(viewer, sp => sp.GetRequiredService<AchFileService>().DailyTotalsAsync(null, asOf));
        return [.. all.Where(t => t.LenderCode == s.LenderCode)];
    }

    [Fact]
    public async Task A_posted_debit_adds_up_sent_posted_and_net_expected_and_checks_out()
    {
        var p = await PostedDebitAsync();
        var day = Assert.Single(await TotalsAsync(p.Setup, D(11, 3)));
        Assert.Equal((D(10, 30), 1, 100m, 0, 1, 100m, 0, 0m, 100m, "OK", false),
            (day.EffectiveDate, day.DebitCount, day.DebitAmount, day.Prenotes, day.PostedCount, day.PostedAmount, day.ReturnedCount, day.ReturnedAmount, day.NetExpected, day.Check, day.NeedsLook));
    }

    [Fact]
    public async Task A_returned_debit_is_counted_and_comes_off_the_net_expected()
    {
        var p = await PostedDebitAsync();
        await LoadAsync("r01.ach", ReturnFile(p, "R01"));
        var day = Assert.Single(await TotalsAsync(p.Setup, D(11, 3)));
        Assert.Equal((1, 100m, 1, 100m, 0m, "OK"), (day.DebitCount, day.DebitAmount, day.ReturnedCount, day.ReturnedAmount, day.NetExpected, day.Check));
    }

    [Fact]
    public async Task A_debit_not_yet_due_is_not_a_problem_but_one_past_its_date_and_not_posted_needs_a_look()
    {
        var s = await NewLenderAsync();
        await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29)); // builds the file for Oct 30; the posting happens in the Oct 30 run

        var early = Assert.Single(await TotalsAsync(s, D(10, 29)));
        Assert.Equal(("Not due yet", false, 0), (early.Check, early.NeedsLook, early.PostedCount));

        var late = Assert.Single(await TotalsAsync(s, D(11, 3)));
        Assert.Equal(("Needs a look: 1 not posted", true, 1), (late.Check, late.NeedsLook, late.OpenCount));
    }

    [Fact]
    public async Task Prenotes_are_counted_apart_from_the_debits_and_the_window_is_thirty_days()
    {
        var s = await NewLenderAsync();
        await SendPrenotesAsync(s);
        await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29));
        var day = Assert.Single(await TotalsAsync(s, D(11, 3)));
        Assert.Equal((0, 0m, 1, "OK"), (day.DebitCount, day.DebitAmount, day.Prenotes, day.Check));

        Assert.Empty(await TotalsAsync(s, D(12, 15))); // more than 30 days after the debit date
    }

    [Fact]
    public async Task The_totals_need_permission_to_see_the_ach_files_page()
    {
        var nobody = await StaffWithAsync(View(nameof(Loan), nameof(Loan.LoanNumber)));
        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() => AsStaff(nobody, sp => sp.GetRequiredService<AchFileService>().DailyTotalsAsync(null)));
    }
}
