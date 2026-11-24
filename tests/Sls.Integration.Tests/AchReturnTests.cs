using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Editing;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// The return side of the ACH job (R-112 – R-115): the bank's return file is matched to the debit by trace number, the payment is reversed as Returned with the bank's
/// code, the return rule decides what else happens, and a notification of change waits for staff. Uses the loan and helpers of <see cref="AchOriginationTests"/>.
/// </summary>
public partial class AchOriginationTests
{
    private static readonly AchFileHeader BankHeader = new("091000019", "TEXAS SCHOLARSHIP", "1234567890", "TEST BANK", new DateTime(2026, 10, 31, 9, 30, 0), "A");

    private sealed record Posted(Setup Setup, int LoanId, AchEntry Entry);

    /// <summary>A lender with an ACH loan whose debit has been built and posted (a $100 payment on Oct 30).</summary>
    private async Task<Posted> PostedDebitAsync(bool fee = false, bool noGroup = false)
    {
        var s = await NewLenderAsync();
        var loanId = await LoadAchLoanAsync(s);
        // A loan with no billing group is billed and debited on its own details (the debit is saved with the loan, not a group).
        if (noGroup)
            await fixture.AsUser(System, async db => { await db.Loans.Where(l => l.LoanId == loanId).ExecuteUpdateAsync(u => u.SetProperty(l => l.BillingGroupId, (int?)null)); });
        if (fee)
            await fixture.AsUser(System, async db =>
            {
                var program = await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == s.TypeCode);
                (program.ReturnedPaymentFeeEnabled, program.ReturnedPaymentFeeAmount) = (true, 25m);
                await db.SaveChangesAsync();
            });
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29));
        await RunAsync(D(10, 30));
        var entry = (await EntriesAsync(loanId)).Single();
        Assert.Equal(AchEntryStatuses.Posted, entry.Status);
        return new Posted(s, loanId, entry);
    }

    private static string ReturnFile(Posted p, string code, decimal? amount = null, string returnTrace = "021000020000011", bool change = false, string? corrected = null, string time = "A") =>
        NachaReturnFileSample.Build(BankHeader with { FileIdModifier = time }, "TX SCHOLARSHIP", p.Setup.LenderCode, "09100001", D(11, 2),
            [new AchSampleReturn(p.Entry.TraceNumber, returnTrace, code, amount ?? p.Entry.Amount, "021000021", "123456789", "00000588", "ANN BORROWER", change, corrected)]);

    private Task<AchLoadResult> LoadAsync(string name, string text) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchReturnService>().LoadAsync(name, Encoding.ASCII.GetBytes(text)));

    private Task<Loan> LoanOfAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    [Fact]
    public async Task An_insufficient_funds_return_reverses_the_payment_as_returned_with_the_code_charges_the_fee_once_and_keeps_the_borrower_on_ach()
    {
        var p = await PostedDebitAsync(fee: true);
        var result = await LoadAsync("r01.ach", ReturnFile(p, "R01"));
        Assert.Equal((1, 1, 0, 0, 0), (result.Returns, result.Reversed, result.Unmatched, result.Review, result.Notices));
        Assert.Null(result.Refused);

        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(x => x.GroupPaymentId == p.Entry.GroupPaymentId && x.LoanId == p.LoanId));
        Assert.Equal((true, ReversalReasons.Returned, "R01"), (payment.IsReversed, payment.ReversalReason, payment.AchReturnCode));
        var group = await fixture.AsUser(System, (_, db) => db.GroupPayments.AsNoTracking().SingleAsync(x => x.GroupPaymentId == p.Entry.GroupPaymentId));
        Assert.Equal((true, "R01"), (group.IsReversed, group.AchReturnCode));
        var fees = await fixture.AsUser(System, (_, db) => db.LoanFees.AsNoTracking().Where(f => f.LoanId == p.LoanId).ToListAsync());
        Assert.Equal(25m, Assert.Single(fees).Amount);

        var entry = (await EntriesAsync(p.LoanId)).Single();
        Assert.Equal(AchEntryStatuses.Returned, entry.Status);
        var record = await fixture.AsUser(System, (_, db) => db.AchReturns.AsNoTracking().SingleAsync(r => r.AchEntryId == entry.AchEntryId));
        Assert.Equal(("R01", AchReturnDispositions.Reversed, AchReturnActions.Retry, p.Entry.TraceNumber), (record.ReasonCode, record.Disposition, record.ReturnRuleAction, record.OriginalTraceNumber));
        Assert.Equal(1000m, (await LoanOfAsync(p.LoanId)).PrincipalBalance); // the payment is gone
        Assert.Equal(PaymentMethods.Ach, (await LoanOfAsync(p.LoanId)).PaymentMethod); // R01 is a retry: still on ACH

        // The same file again, and the same return in another file, change nothing more.
        Assert.True((await LoadAsync("r01-again.ach", ReturnFile(p, "R01"))).DuplicateFile);
        var resent = await LoadAsync("r01-resent.ach", ReturnFile(p, "R01", time: "B"));
        Assert.Equal((1, 0, 1), (resent.Returns, resent.Reversed, resent.Duplicates));
        Assert.Single(await fixture.AsUser(System, (_, db) => db.LoanFees.AsNoTracking().Where(f => f.LoanId == p.LoanId).ToListAsync()));
    }

    [Fact]
    public async Task An_account_closed_return_takes_the_loan_off_ach_and_a_not_authorized_return_does_too_and_is_listed_for_review()
    {
        var closed = await PostedDebitAsync(fee: true);
        var r02 = await LoadAsync("r02.ach", ReturnFile(closed, "R02"));
        Assert.Equal(1, r02.Reversed);
        Assert.Equal(PaymentMethods.PaperBill, (await LoanOfAsync(closed.LoanId)).PaymentMethod);
        Assert.Empty(await fixture.AsUser(System, (_, db) => db.LoanFees.AsNoTracking().Where(f => f.LoanId == closed.LoanId).ToListAsync())); // R02 doesn't charge the fee

        var unauthorized = await PostedDebitAsync();
        var r10 = await LoadAsync("r10.ach", ReturnFile(unauthorized, "R10"));
        Assert.Equal((0, 1), (r10.Reversed, r10.Review));
        Assert.True(r10.NeedsAttention);
        Assert.Equal(PaymentMethods.PaperBill, (await LoanOfAsync(unauthorized.LoanId)).PaymentMethod);
        var record = await fixture.AsUser(System, (_, db) => db.AchReturns.AsNoTracking().SingleAsync(r => r.OriginalTraceNumber == unauthorized.Entry.TraceNumber));
        Assert.Equal(AchReturnDispositions.Review, record.Disposition);

        // A code that isn't in the rules table is treated as a review.
        var unknown = await PostedDebitAsync();
        Assert.Equal(1, (await LoadAsync("r99.ach", ReturnFile(unknown, "R99"))).Review);
    }

    [Fact]
    public async Task A_return_nobody_sent_is_listed_unmatched_and_an_amount_that_differs_is_left_for_a_person()
    {
        var p = await PostedDebitAsync();
        var other = NachaReturnFileSample.Build(BankHeader, "TX SCHOLARSHIP", p.Setup.LenderCode, "09100001", D(11, 2),
            [new AchSampleReturn("091000019999999", "021000020000022", "R01", 100m, "021000021", "123456789", "00000588", "ANN BORROWER")]);
        var unmatched = await LoadAsync("unmatched.ach", other);
        Assert.Equal((1, 1, 0), (unmatched.Returns, unmatched.Unmatched, unmatched.Reversed));

        var wrongAmount = await LoadAsync("amount.ach", ReturnFile(p, "R01", amount: 40m, returnTrace: "021000020000033"));
        Assert.Equal((0, 1), (wrongAmount.Reversed, wrongAmount.Review));
        Assert.Equal(AchEntryStatuses.Posted, (await EntriesAsync(p.LoanId)).Single().Status); // nothing was reversed
        Assert.False(await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().AnyAsync(x => x.LoanId == p.LoanId && x.IsReversed)));
    }

    [Fact]
    public async Task A_notification_of_change_leaves_the_payment_alone_and_waits_for_staff_to_apply_or_reject_it()
    {
        var p = await PostedDebitAsync();
        var result = await LoadAsync("noc.ach", ReturnFile(p, "C01", amount: 0m, change: true, corrected: "987654321"));
        Assert.Equal((0, 1), (result.Reversed, result.Notices));
        Assert.Equal(AchEntryStatuses.Posted, (await EntriesAsync(p.LoanId)).Single().Status); // the payment stands
        var notice = await fixture.AsUser(System, (_, db) => db.AchNotifications.AsNoTracking().SingleAsync(n => n.OriginalTraceNumber == p.Entry.TraceNumber));
        Assert.Equal((AchNotificationStatuses.Pending, "C01"), (notice.Status, notice.ChangeCode));

        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<AchReturnService>().ApplyNotificationAsync(notice.AchNotificationId, notice.RowVersion, "Bank sent a new number"); return 0; });
        var group = await fixture.AsUser(System, (_, db) => db.BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == p.Entry.BillingGroupId));
        Assert.Equal("987654321", await fixture.AsUser(System, (sp, _) => Task.FromResult(sp.GetRequiredService<ISensitiveDataProtector>().Unprotect(group.AchAccountNumber!))));
        var applied = await fixture.AsUser(System, (_, db) => db.AchNotifications.AsNoTracking().SingleAsync(n => n.AchNotificationId == notice.AchNotificationId));
        Assert.Equal((AchNotificationStatuses.Applied, "Bank sent a new number"), (applied.Status, applied.ReviewNote));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, async (sp, _) =>
            { await sp.GetRequiredService<AchReturnService>().ApplyNotificationAsync(notice.AchNotificationId, applied.RowVersion, null); return 0; }));

        // Another notice: rejecting needs a reason; a code Pegasus doesn't apply can't be applied.
        var second = await LoadAsync("noc2.ach", ReturnFile(p, "C07", amount: 0m, change: true, corrected: "021000021", returnTrace: "021000020000044"));
        Assert.Equal(1, second.Notices);
        var c07 = await fixture.AsUser(System, (_, db) => db.AchNotifications.AsNoTracking().SingleAsync(n => n.ChangeCode == "C07" && n.OriginalTraceNumber == p.Entry.TraceNumber));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, async (sp, _) =>
            { await sp.GetRequiredService<AchReturnService>().ApplyNotificationAsync(c07.AchNotificationId, c07.RowVersion, null); return 0; }));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, async (sp, _) =>
            { await sp.GetRequiredService<AchReturnService>().RejectNotificationAsync(c07.AchNotificationId, c07.RowVersion, " "); return 0; }));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<AchReturnService>().RejectNotificationAsync(c07.AchNotificationId, c07.RowVersion, "Done by hand"); return 0; });
        Assert.Equal(AchNotificationStatuses.Rejected, (await fixture.AsUser(System, (_, db) => db.AchNotifications.AsNoTracking().SingleAsync(n => n.AchNotificationId == c07.AchNotificationId))).Status);
    }

    [Fact]
    public async Task A_demo_return_file_made_for_a_built_debit_is_loaded_and_reverses_its_payment()
    {
        var p = await PostedDebitAsync();
        var folder = Path.Combine(Path.GetTempPath(), "sls-ach-demo-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = await fixture.AsUser(System, (sp, _) => DemoReturnFile.MakeAsync(sp, p.Entry.TraceNumber, "R01", folder));
            Assert.StartsWith(p.Setup.LenderCode + "_RETURN_R01_", Path.GetFileName(path));
            var result = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchReturnService>().LoadAsync(Path.GetFileName(path), File.ReadAllBytes(path)));
            Assert.Equal((1, 1, (string?)null), (result.Returns, result.Reversed, result.Refused));
            Assert.Equal(AchEntryStatuses.Returned, (await EntriesAsync(p.LoanId)).Single().Status);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task A_file_with_a_wrong_total_is_refused_whole_and_nothing_in_it_is_applied()
    {
        var p = await PostedDebitAsync();
        var lines = ReturnFile(p, "R01").Split("\r\n").ToList();
        lines[4] = lines[4][..20] + "000000000001" + lines[4][32..]; // the batch control's debit total
        var result = await LoadAsync("bad.ach", string.Join("\r\n", lines));
        Assert.NotNull(result.Refused);
        Assert.Equal(0, result.Reversed);
        Assert.Equal(AchEntryStatuses.Posted, (await EntriesAsync(p.LoanId)).Single().Status);
        var file = await fixture.AsUser(System, (_, db) => db.AchFiles.AsNoTracking().SingleAsync(f => f.AchFileId == result.AchFileId));
        Assert.Equal(AchFileStatuses.Rejected, file.Status);
        Assert.Empty(await fixture.AsUser(System, (_, db) => db.AchReturns.AsNoTracking().Where(r => r.AchFileId == file.AchFileId).ToListAsync()));
    }

    [Fact]
    public async Task The_pickup_loads_a_file_that_has_stopped_changing_moves_it_and_leaves_a_fresh_one_a_temporary_one_and_a_bad_one_where_they_belong()
    {
        var p = await PostedDebitAsync();
        var root = Path.Combine(Path.GetTempPath(), "sls-ach-inbound-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settled = Path.Combine(root, "settled.ach");
            await File.WriteAllTextAsync(settled, ReturnFile(p, "R01"));
            File.SetLastWriteTimeUtc(settled, DateTime.UtcNow.AddMinutes(-10));
            var fresh = Path.Combine(root, "fresh.ach");
            await File.WriteAllTextAsync(fresh, "still being copied");
            var temporary = Path.Combine(root, "partial.ach.tmp");
            await File.WriteAllTextAsync(temporary, "x");
            File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow.AddMinutes(-10));
            var junk = Path.Combine(root, "junk.ach");
            await File.WriteAllTextAsync(junk, "this is not a bank file");
            File.SetLastWriteTimeUtc(junk, DateTime.UtcNow.AddMinutes(-10));

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [AchReturnPickup.InboundFolderSetting] = root }).Build();
            var picked = await fixture.AsUser(System, (sp, _) => new AchReturnPickup(sp.GetRequiredService<AchReturnService>(), configuration, TimeProvider.System).RunAsync(dryRun: false));

            Assert.Equal("loaded", picked.Single(x => x.FileName == "settled.ach").Outcome);
            Assert.Equal("error", picked.Single(x => x.FileName == "junk.ach").Outcome);
            Assert.Equal("waiting: still changing", picked.Single(x => x.FileName == "fresh.ach").Outcome);
            Assert.DoesNotContain(picked, x => x.FileName == "partial.ach.tmp");

            Assert.False(File.Exists(settled));
            Assert.True(File.Exists(Path.Combine(root, "processed", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), "settled.ach")));
            Assert.True(File.Exists(Path.Combine(root, "error", "junk.ach")));
            Assert.True(File.Exists(Path.Combine(root, "error", "junk.ach.reason.txt")));
            Assert.True(File.Exists(fresh) && File.Exists(temporary)); // untouched
            Assert.Equal(AchEntryStatuses.Returned, (await EntriesAsync(p.LoanId)).Single().Status);

            // Nothing new the next time round: the settled file is already processed, the fresh one is still waiting.
            var again = await fixture.AsUser(System, (sp, _) => new AchReturnPickup(sp.GetRequiredService<AchReturnService>(), configuration, TimeProvider.System).RunAsync(dryRun: false));
            Assert.DoesNotContain(again, x => x.Outcome is "loaded" or "error");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
