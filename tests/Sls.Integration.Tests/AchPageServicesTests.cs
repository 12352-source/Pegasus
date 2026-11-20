using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// What the ACH Files, ACH Exceptions and ACH Return Rules pages rely on: the file list and detail, downloading and loading by hand with the right permissions,
/// the exceptions list and marking items handled, and the return rules table. Uses the helpers of <see cref="AchOriginationTests"/>.
/// </summary>
public partial class AchOriginationTests
{
    /// <summary>A staff member with exactly these fields: (entity, field, access), where the field "*" is Add new records.</summary>
    private Task<int> StaffWithAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"ach-{Guid.NewGuid():N}@example.test", DisplayName = "ACH staff" };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field == "*" ? FieldCatalog.CreateField : g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private static (string, string, string) View(string entity, string field) => (entity, field, AccessLevels.Inquiry);
    private static (string, string, string) Update(string entity, string field) => (entity, field, AccessLevels.Update);

    private Task<T> AsStaff<T>(int user, Func<IServiceProvider, Task<T>> call) => fixture.AsUser(user, (sp, _) => call(sp));

    private Task AsStaff(int user, Func<IServiceProvider, Task> call) => fixture.AsUser(user, async (sp, _) => { await call(sp); return 0; });

    [Fact]
    public async Task The_file_list_and_detail_name_each_debit_without_a_bank_number_and_downloading_needs_the_content_permission()
    {
        var p = await PostedDebitAsync();
        var viewer = await StaffWithAsync(View(nameof(AchFile), nameof(AchFile.AchFileId)), View(nameof(AchEntry), nameof(AchEntry.TraceNumber)));
        var downloader = await StaffWithAsync(View(nameof(AchFile), nameof(AchFile.AchFileId)), View(nameof(AchFile), nameof(AchFile.Content)), View(nameof(AchEntry), nameof(AchEntry.TraceNumber)));

        var list = await AsStaff(viewer, sp => sp.GetRequiredService<AchFileService>().ListAsync(null, AchFileDirections.Origination));
        var row = Assert.Single(list.Where(f => f.AchFileId == p.Entry.AchFileId));
        Assert.Equal((p.Setup.LenderCode, AchFileDirections.Origination, 1m * 100m), (row.LenderCode, row.Direction, row.TotalDebit));

        var detail = (await AsStaff(viewer, sp => sp.GetRequiredService<AchFileService>().GetAsync(p.Entry.AchFileId)))!;
        Assert.False(detail.CanDownload);
        var entry = Assert.Single(detail.Entries);
        Assert.StartsWith("Group ", entry.For);
        Assert.Equal((p.Entry.TraceNumber, AchEntryStatuses.Posted), (entry.TraceNumber, entry.Status));
        Assert.DoesNotContain("123456789", entry.For + entry.TraceNumber); // never a bank number

        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(viewer, sp => sp.GetRequiredService<AchFileService>().DownloadAsync(p.Entry.AchFileId)));
        Assert.True((await AsStaff(downloader, sp => sp.GetRequiredService<AchFileService>().GetAsync(p.Entry.AchFileId)))!.CanDownload);
        var (name, bytes) = await AsStaff(downloader, sp => sp.GetRequiredService<AchFileService>().DownloadAsync(p.Entry.AchFileId));
        Assert.EndsWith(".ach", name);
        Assert.Empty(NachaFile.Check(Encoding.ASCII.GetString(bytes)));
        var stored = await fixture.AsUser(System, (_, db) => db.AchFiles.AsNoTracking().SingleAsync(f => f.AchFileId == p.Entry.AchFileId));
        Assert.Equal(AchFileStatuses.Downloaded, stored.Status);

        var nobody = await StaffWithAsync(View(nameof(Loan), nameof(Loan.LoanNumber)));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(nobody, sp => sp.GetRequiredService<AchFileService>().ListAsync(null, null)));
    }

    [Fact]
    public async Task Staff_can_load_a_bank_file_by_hand_only_with_add_new_records_and_the_reversal_permissions()
    {
        var p = await PostedDebitAsync();
        var text = ReturnFile(p, "R01");
        var viewer = await StaffWithAsync(View(nameof(AchFile), nameof(AchFile.AchFileId)));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(viewer, sp => sp.GetRequiredService<AchFileService>().LoadAsync("hand.ach", Encoding.ASCII.GetBytes(text))));

        var loader = await StaffWithAsync(View(nameof(AchFile), nameof(AchFile.AchFileId)), (nameof(AchFile), "*", AccessLevels.Update),
            Update(nameof(Payment), nameof(Payment.IsReversed)), Update(nameof(GroupPayment), nameof(GroupPayment.IsReversed)));
        var result = await AsStaff(loader, sp => sp.GetRequiredService<AchFileService>().LoadAsync("hand.ach", Encoding.ASCII.GetBytes(text)));
        Assert.Equal((1, 1, (string?)null), (result.Returns, result.Reversed, result.Refused));
        Assert.Equal(AchEntryStatuses.Returned, (await EntriesAsync(p.LoanId)).Single().Status);
    }

    [Fact]
    public async Task The_exceptions_list_shows_what_needs_a_person_oldest_first_and_marking_it_handled_needs_a_note_and_the_permission()
    {
        var review = await PostedDebitAsync();
        await LoadAsync("r10.ach", ReturnFile(review, "R10")); // a review return
        var unmatchedPosted = await PostedDebitAsync();
        await LoadAsync("unmatched.ach", NachaReturnFileSample.Build(BankHeader, "TX SCHOLARSHIP", unmatchedPosted.Setup.LenderCode, "09100001", D(11, 2),
            [new AchSampleReturn("091000019999998", "021000020000055", "R01", 100m, "021000021", "123456789", "00000588", "ANN BORROWER")]));
        var noticeDebit = await PostedDebitAsync();
        await LoadAsync("noc.ach", ReturnFile(noticeDebit, "C01", amount: 0m, change: true, corrected: "987654321"));
        var badFile = await PostedDebitAsync();
        var lines = ReturnFile(badFile, "R01").Split("\r\n").ToList();
        lines[4] = lines[4][..20] + "000000000001" + lines[4][32..];
        var refused = await LoadAsync("bad.ach", string.Join("\r\n", lines));
        var problem = await PostedDebitAsync();
        await fixture.AsUser(System, async db =>
        {
            var e = await db.AchEntries.SingleAsync(x => x.AchEntryId == problem.Entry.AchEntryId);
            (e.Status, e.Problem) = (AchEntryStatuses.Problem, "The loan was paid off first");
            await db.SaveChangesAsync();
        });

        var viewer = await StaffWithAsync(View(nameof(AchReturn), nameof(AchReturn.AchReturnId)));
        var data = await AsStaff(viewer, sp => sp.GetRequiredService<AchExceptionService>().ListAsync());
        Assert.False(data.CanResolve);
        Assert.Contains(data.Returns, r => r.ReasonCode == "R10" && r.Disposition == AchReturnDispositions.Review && r.LenderCode == review.Setup.LenderCode);
        Assert.Contains(data.Returns, r => r.Disposition == AchReturnDispositions.Unmatched && r.For == "no matching debit");
        Assert.Contains(data.Notices, n => n.ChangeCode == "C01" && n.CanApply && n.LenderCode == noticeDebit.Setup.LenderCode);
        Assert.Contains(data.Files, f => f.AchFileId == refused.AchFileId && f.Direction == AchFileDirections.Return);
        Assert.Contains(data.Entries, e => e.AchEntryId == problem.Entry.AchEntryId && e.Problem == "The loan was paid off first");
        Assert.Equal(data.Returns.Select(r => r.AchReturnId).Order().ToList(), data.Returns.Select(r => r.AchReturnId).ToList()); // oldest first

        var reviewRow = data.Returns.First(r => r.ReasonCode == "R10" && r.LenderCode == review.Setup.LenderCode);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(viewer, sp => sp.GetRequiredService<AchExceptionService>().ResolveReturnAsync(reviewRow.AchReturnId, reviewRow.RowVersion, "Called her")));
        var worker = await StaffWithAsync(View(nameof(AchReturn), nameof(AchReturn.AchReturnId)), Update(nameof(AchReturn), nameof(AchReturn.ResolvedDate)),
            Update(nameof(AchEntry), nameof(AchEntry.ResolvedDate)), Update(nameof(AchFile), nameof(AchFile.ResolvedDate)));
        await Assert.ThrowsAsync<ValidationException>(() => AsStaff(worker, sp => sp.GetRequiredService<AchExceptionService>().ResolveReturnAsync(reviewRow.AchReturnId, reviewRow.RowVersion, " ")));
        await AsStaff(worker, async sp => { await sp.GetRequiredService<AchExceptionService>().ResolveReturnAsync(reviewRow.AchReturnId, reviewRow.RowVersion, "Called her"); return 0; });
        var entryRow = data.Entries.First(e => e.AchEntryId == problem.Entry.AchEntryId);
        await AsStaff(worker, async sp => { await sp.GetRequiredService<AchExceptionService>().ResolveEntryAsync(entryRow.AchEntryId, entryRow.RowVersion, "Paid by check"); return 0; });
        var fileRow = data.Files.First(f => f.AchFileId == refused.AchFileId);
        await AsStaff(worker, async sp => { await sp.GetRequiredService<AchExceptionService>().ResolveFileAsync(fileRow.AchFileId, fileRow.RowVersion, "Asked the bank to resend"); return 0; });

        var after = await AsStaff(worker, sp => sp.GetRequiredService<AchExceptionService>().ListAsync());
        Assert.DoesNotContain(after.Returns, r => r.AchReturnId == reviewRow.AchReturnId);
        Assert.DoesNotContain(after.Entries, e => e.AchEntryId == problem.Entry.AchEntryId);
        Assert.DoesNotContain(after.Files, f => f.AchFileId == refused.AchFileId);
        Assert.Contains(after.Returns, r => r.Disposition == AchReturnDispositions.Unmatched); // the unmatched one is still waiting
        await Assert.ThrowsAsync<ValidationException>(() => AsStaff(worker, sp => sp.GetRequiredService<AchExceptionService>().ResolveReturnAsync(reviewRow.AchReturnId, reviewRow.RowVersion, "Again")));
        var saved = await fixture.AsUser(System, (_, db) => db.AchReturns.AsNoTracking().SingleAsync(r => r.AchReturnId == reviewRow.AchReturnId));
        Assert.Equal(("Called her", worker), (saved.ResolutionNote, saved.ResolvedByUserId ?? 0));
    }

    [Fact]
    public async Task The_return_rules_table_checks_the_code_the_action_and_the_retries_and_a_deleted_rule_makes_that_code_a_review()
    {
        var editor = await StaffWithAsync((nameof(AchReturnRule), "*", AccessLevels.Update),
            Update(nameof(AchReturnRule), nameof(AchReturnRule.Description)), Update(nameof(AchReturnRule), nameof(AchReturnRule.Action)), Update(nameof(AchReturnRule), nameof(AchReturnRule.MaxRetries)),
            Update(nameof(AchReturnRule), nameof(AchReturnRule.ChargeReturnedFee)), Update(nameof(AchReturnRule), nameof(AchReturnRule.IsActive)), Update(nameof(AchReturnRule), nameof(AchReturnRule.ReasonCode)));

        var rules = await AsStaff(editor, sp => sp.GetRequiredService<AchReturnRuleService>().ListAsync());
        Assert.Contains(rules, r => r.ReasonCode == "R01" && r.Action == AchReturnActions.Retry && r.ChargeReturnedFee);

        Task Save(AchReturnRule rule, bool isNew) => AsStaff(editor, async sp => { await sp.GetRequiredService<AchReturnRuleService>().SaveAsync(rule, isNew); return 0; });
        await Assert.ThrowsAsync<ValidationException>(() => Save(new AchReturnRule { ReasonCode = "X1", Description = "Bad code", Action = AchReturnActions.None }, true));
        await Assert.ThrowsAsync<ValidationException>(() => Save(new AchReturnRule { ReasonCode = "R12", Description = " ", Action = AchReturnActions.None }, true));
        await Assert.ThrowsAsync<ValidationException>(() => Save(new AchReturnRule { ReasonCode = "R12", Description = "Retry without a count", Action = AchReturnActions.Retry }, true));
        await Assert.ThrowsAsync<ValidationException>(() => Save(new AchReturnRule { ReasonCode = "R01", Description = "Duplicate", Action = AchReturnActions.None }, true));
        await Assert.ThrowsAsync<ValidationException>(() => Save(new AchReturnRule { ReasonCode = "R12", Description = "Strange action", Action = "EXPLODE" }, true));

        await Save(new AchReturnRule { ReasonCode = "r12", Description = "Item not subject to the entry", Action = AchReturnActions.StopAch, MaxRetries = 5 }, true);
        var made = (await AsStaff(editor, sp => sp.GetRequiredService<AchReturnRuleService>().ListAsync())).Single(r => r.ReasonCode == "R12");
        Assert.Equal((AchReturnActions.StopAch, (byte?)null), (made.Action, made.MaxRetries)); // retries only mean something for Retry

        made.Action = AchReturnActions.Retry;
        made.MaxRetries = 2;
        await Save(made, false);
        Assert.Equal((byte?)2, (await AsStaff(editor, sp => sp.GetRequiredService<AchReturnRuleService>().ListAsync())).Single(r => r.ReasonCode == "R12").MaxRetries);

        // A deleted rule: that code is then a review, as any code that isn't in the table.
        var p = await PostedDebitAsync();
        await fixture.AsUser(System, async (sp, _) => { var r = (await sp.GetRequiredService<AchReturnRuleService>().ListAsync()).Single(x => x.ReasonCode == "R12"); await sp.GetRequiredService<AchReturnRuleService>().DeleteAsync("R12", r.RowVersion); return 0; });
        Assert.DoesNotContain(await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchReturnRuleService>().ListAsync()), r => r.ReasonCode == "R12");
        Assert.Equal(1, (await LoadAsync("r12.ach", ReturnFile(p, "R12"))).Review);
    }

}
