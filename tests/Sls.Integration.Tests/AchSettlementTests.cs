using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The bank's settled amount, typed in on the Daily totals (Q-162 d, decided 2026-11-24): shown next to net expected with the difference, a difference makes the day need a look,
/// typing it again replaces it, and the permissions decide who sees and who types it. Uses the helpers of <see cref="AchOriginationTests"/>; the debit is $100 on Fri Oct 30.
/// </summary>
public partial class AchOriginationTests
{
    private Task<int> SettlementStaffAsync(bool canSee = true, bool canType = true, bool canAddNew = true)
    {
        var grants = new List<(string, string, string)> { View(nameof(AchFile), nameof(AchFile.AchFileId)) };
        if (canSee) grants.Add(canType ? Update(nameof(AchSettlement), nameof(AchSettlement.SettledAmount)) : View(nameof(AchSettlement), nameof(AchSettlement.SettledAmount)));
        if (canAddNew) grants.Add(Update(nameof(AchSettlement), FieldCatalog.CreateField));
        return StaffWithAsync([.. grants]);
    }

    private async Task<List<AchFileService.AchDailyTotal>> FilteredAsync(int staff, Setup s, DateOnly asOf)
    {
        var all = await fixture.AsUser(staff, (sp, _) => sp.GetRequiredService<AchFileService>().DailyTotalsAsync(null, asOf));
        return [.. all.Where(t => t.LenderCode == s.LenderCode)];
    }

    private Task<int> LenderIdAsync(Setup s) => fixture.AsUser(System, (_, db) => db.Lenders.Where(l => l.LenderCode == s.LenderCode).Select(l => l.LenderId).SingleAsync());

    private Task SetSettledAsync(int staff, int lenderId, DateOnly day, decimal amount) =>
        AsStaff(staff, sp => sp.GetRequiredService<AchFileService>().SetSettledAsync(lenderId, day, amount));

    [Fact]
    public async Task A_typed_settled_amount_shows_with_its_difference_and_a_difference_needs_a_look_and_typing_again_replaces_it()
    {
        var p = await PostedDebitAsync();
        var staff = await SettlementStaffAsync();
        var lenderId = await LenderIdAsync(p.Setup);

        var before = Assert.Single(await FilteredAsync(staff, p.Setup, D(11, 3)));
        Assert.Equal((null, null, "OK"), (before.SettledAmount, before.Difference, before.Check));

        await SetSettledAsync(staff, lenderId, D(10, 30), 95m); // the bank settled $5 less than the $100 expected
        var short95 = Assert.Single(await FilteredAsync(staff, p.Setup, D(11, 3)));
        Assert.Equal((95m, -5m, true), (short95.SettledAmount, short95.Difference, short95.NeedsLook));
        Assert.Contains("$5.00 less than net expected", short95.Check);

        await SetSettledAsync(staff, lenderId, D(10, 30), 100m); // typed again: replaces it, and the day is fine
        var exact = Assert.Single(await FilteredAsync(staff, p.Setup, D(11, 3)));
        Assert.Equal((100m, 0m, false, "OK"), (exact.SettledAmount, exact.Difference, exact.NeedsLook, exact.Check));

        // A return that arrives afterwards changes net expected, so the figure typed before no longer agrees.
        await LoadAsync("r01.ach", ReturnFile(p, "R01"));
        var afterReturn = Assert.Single(await FilteredAsync(staff, p.Setup, D(11, 3)));
        Assert.Equal((0m, 100m, true), (afterReturn.NetExpected, afterReturn.Difference, afterReturn.NeedsLook));
        Assert.Contains("$100.00 more than net expected", afterReturn.Check);
    }

    [Fact]
    public async Task Who_can_see_and_who_can_type_the_settled_amount_follows_the_permissions()
    {
        var p = await PostedDebitAsync();
        var lenderId = await LenderIdAsync(p.Setup);

        var typist = await SettlementStaffAsync();
        await SetSettledAsync(typist, lenderId, D(10, 30), 100m);

        var onlyLooks = await SettlementStaffAsync(canType: false);
        Assert.Equal(100m, Assert.Single(await FilteredAsync(onlyLooks, p.Setup, D(11, 3))).SettledAmount);
        await Assert.ThrowsAsync<FieldPermissionException>(() => SetSettledAsync(onlyLooks, lenderId, D(10, 30), 90m));

        var cannotSee = await SettlementStaffAsync(canSee: false, canAddNew: false);
        var hidden = Assert.Single(await FilteredAsync(cannotSee, p.Setup, D(11, 3)));
        Assert.Equal((null, "OK"), (hidden.SettledAmount, hidden.Check)); // the figure, and what it says about the day, are not shown to them
        await Assert.ThrowsAsync<FieldPermissionException>(() => SetSettledAsync(cannotSee, lenderId, D(10, 30), 90m));

        // Changing a figure already typed needs only the amount field; the first figure of a day also needs Add new records.
        var newDay = await PostedDebitAsync();
        var cannotAddNew = await SettlementStaffAsync(canAddNew: false);
        var newLender = await LenderIdAsync(newDay.Setup);
        await Assert.ThrowsAsync<FieldPermissionException>(() => SetSettledAsync(cannotAddNew, newLender, D(10, 30), 100m));
        await SetSettledAsync(typist, newLender, D(10, 30), 100m);
        await SetSettledAsync(cannotAddNew, newLender, D(10, 30), 90m);
        Assert.Equal(90m, Assert.Single(await FilteredAsync(typist, newDay.Setup, D(11, 3))).SettledAmount);
    }

    [Fact]
    public async Task A_settled_amount_must_be_dollars_and_cents_not_negative_and_for_a_day_with_a_debit_file()
    {
        var p = await PostedDebitAsync();
        var lenderId = await LenderIdAsync(p.Setup);
        var typist = await SettlementStaffAsync();

        await Assert.ThrowsAsync<ValidationException>(() => SetSettledAsync(typist, lenderId, D(10, 30), -1m));
        await Assert.ThrowsAsync<ValidationException>(() => SetSettledAsync(typist, lenderId, D(10, 30), 99.999m));
        await Assert.ThrowsAsync<ValidationException>(() => SetSettledAsync(typist, lenderId, D(10, 30), AchFileService.MaxSettledAmount + 0.01m));
        var noFile = await Assert.ThrowsAsync<ValidationException>(() => SetSettledAsync(typist, lenderId, D(10, 31), 100m));
        Assert.Contains("no debit file", noFile.Message);
        Assert.Null(Assert.Single(await FilteredAsync(typist, p.Setup, D(11, 3))).SettledAmount);

        await SetSettledAsync(typist, lenderId, D(10, 30), 0m); // zero is a real figure (a day the bank settled nothing)
        Assert.Equal(0m, Assert.Single(await FilteredAsync(typist, p.Setup, D(11, 3))).SettledAmount);
    }
}
