using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Prenotes (R-26, Q-167 answers of 2026-11-23): a lender that sends them gets a $0 test entry for each ACH billing group in the next file; a bill whose debit date
/// comes before the lender's wait is over is not debited; new bank details are tested again; a returned prenote takes the group off ACH. Uses the helpers of
/// <see cref="AchOriginationTests"/>: the loan's first bill (Oct 11) has its debit on Fri Oct 30, built in the Oct 29 run.
/// </summary>
public partial class AchOriginationTests
{
    private Task SendPrenotesAsync(Setup s, byte waitDays = 3) => fixture.AsUser(System, async db =>
    {
        var lender = await db.Lenders.SingleAsync(l => l.LenderCode == s.LenderCode);
        (lender.AchSendPrenotes, lender.AchPrenoteWaitDays) = (true, waitDays);
        await db.SaveChangesAsync();
    });

    private Task<BillingGroup> GroupOfAsync(int loanId) => fixture.AsUser(System, async (_, db) =>
        await db.BillingGroups.AsNoTracking().SingleAsync(g => g.Loans.Any(l => l.LoanId == loanId)));

    private Task SetPrenoteDateAsync(int groupId, DateOnly? date) => fixture.AsUser(System, async db =>
    {
        var group = await db.BillingGroups.SingleAsync(g => g.BillingGroupId == groupId);
        group.AchPrenoteDate = date;
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task A_new_ach_account_gets_one_zero_dollar_prenote_in_the_next_file_and_its_first_debit_is_not_sent()
    {
        var s = await NewLenderAsync();
        await SendPrenotesAsync(s);
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));

        var summary = await RunAsync(D(10, 29));
        var built = Assert.Single(summary.Files.Where(f => f.LenderCode == s.LenderCode));
        Assert.Equal((1, 0m, 1, (string?)null), (built.Entries, built.TotalDebit, built.Prenotes, built.Problem));
        Assert.Contains(summary.Skipped, k => k.LenderCode == s.LenderCode && k.Why.Contains("prenote"));

        var entry = Assert.Single(await EntriesAsync(loanId));
        Assert.Equal((true, AchTransactionCodes.SavingsPrenote, 0m, (int?)null, AchEntryStatuses.Built), (entry.IsPrenote, entry.TransactionCode, entry.Amount, entry.BillingStatementId, entry.Status));
        Assert.Equal(D(10, 30), (await GroupOfAsync(loanId)).AchPrenoteDate);

        // The file passes its own checks and holds the account test (code 38), not a debit.
        var text = await File.ReadAllTextAsync(Path.Combine(fixture.PrintFolder, "ach", s.LenderCode, built.FileName), Encoding.ASCII);
        Assert.Empty(NachaFile.Check(text));
        Assert.Equal(("38", "0000000000"), (text.Split("\r\n").Single(l => l.StartsWith('6')).Substring(1, 2), text.Split("\r\n").Single(l => l.StartsWith('6')).Substring(29, 10)));

        // The prenote is never posted as a payment, and it isn't made twice.
        await RunAsync(D(10, 30));
        Assert.Empty(await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).ToListAsync()));
        Assert.DoesNotContain((await RunAsync(D(10, 31))).Files, f => f.LenderCode == s.LenderCode);
        Assert.Single(await EntriesAsync(loanId));
    }

    [Fact]
    public async Task A_tested_account_is_debited_once_the_wait_is_over_and_not_before()
    {
        var s = await NewLenderAsync();
        await SendPrenotesAsync(s);
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        var groupId = (await GroupOfAsync(loanId)).BillingGroupId;

        // Prenoted Wed Oct 28: three banking days later is Mon Nov 2 (Oct 29, Oct 30, then the weekend), after the bill's Oct 30 debit date, so this bill is not debited.
        await SetPrenoteDateAsync(groupId, D(10, 28));
        var early = await RunAsync(D(10, 29));
        Assert.DoesNotContain(early.Files, f => f.LenderCode == s.LenderCode);
        Assert.Contains(early.Skipped, k => k.LenderCode == s.LenderCode && k.Why.Contains("prenote wait ends 2026-11-02"));
        Assert.Empty(await EntriesAsync(loanId));

        // Prenoted Oct 20: the wait ended Oct 23, so the debit goes with no new prenote.
        await SetPrenoteDateAsync(groupId, D(10, 20));
        var ready = await RunAsync(D(10, 29));
        var built = Assert.Single(ready.Files.Where(f => f.LenderCode == s.LenderCode));
        Assert.Equal((1, 100m, 0), (built.Entries, built.TotalDebit, built.Prenotes));
        var entry = Assert.Single(await EntriesAsync(loanId));
        Assert.Equal((false, AchTransactionCodes.SavingsDebit, 100m), (entry.IsPrenote, entry.TransactionCode, entry.Amount));
    }

    [Fact]
    public async Task A_lender_that_does_not_send_prenotes_debits_at_once_as_before()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        var built = Assert.Single((await RunAsync(D(10, 29))).Files.Where(f => f.LenderCode == s.LenderCode));
        Assert.Equal((1, 100m, 0), (built.Entries, built.TotalDebit, built.Prenotes));
        Assert.Null((await GroupOfAsync(loanId)).AchPrenoteDate);
    }

    [Fact]
    public async Task Changing_the_bank_details_or_leaving_ach_means_the_account_is_tested_again()
    {
        var s = await NewLenderAsync();
        await SendPrenotesAsync(s);
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        var groupId = (await GroupOfAsync(loanId)).BillingGroupId;
        await SetPrenoteDateAsync(groupId, D(10, 20));

        // A loan alone in its group changes the group's details with its own.
        var loan = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<LoanService>().SignUpAchAsync(loan.LoanId, loan.RowVersion, "021000021", "987654321", BankAccountTypes.Savings); return 0; });
        Assert.Null((await GroupOfAsync(loanId)).AchPrenoteDate);

        // The group's own sign-up does the same.
        await SetPrenoteDateAsync(groupId, D(10, 20));
        var group = await GroupOfAsync(loanId);
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<BillingGroupService>().SignUpAchAsync(groupId, group.RowVersion, "021000021", "555444333"); return 0; });
        Assert.Null((await GroupOfAsync(loanId)).AchPrenoteDate);

        // Leaving ACH clears it too.
        await SetPrenoteDateAsync(groupId, D(10, 20));
        var current = await GroupOfAsync(loanId);
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<BillingGroupService>().LeaveAchAsync(groupId, current.RowVersion); return 0; });
        Assert.Null((await GroupOfAsync(loanId)).AchPrenoteDate);
    }

    [Fact]
    public async Task A_returned_prenote_takes_the_group_off_ach_and_is_listed_for_staff_and_no_debit_is_sent()
    {
        var s = await NewLenderAsync();
        await SendPrenotesAsync(s);
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29));
        var entry = Assert.Single(await EntriesAsync(loanId));
        Assert.True(entry.IsPrenote);

        var file = NachaReturnFileSample.Build(BankHeader, "TX SCHOLARSHIP", s.LenderCode, "09100001", D(11, 2),
            [new AchSampleReturn(entry.TraceNumber, "021000020000011", "R03", 0m, "021000021", "123456789", "00000588", "ANN BORROWER")]);
        var result = await LoadAsync("prenote-r03.ach", file);
        Assert.Equal((1, 1, 0), (result.Returns, result.Review, result.Reversed));

        var record = await fixture.AsUser(System, (_, db) => db.AchReturns.AsNoTracking().SingleAsync(r => r.OriginalTraceNumber == entry.TraceNumber));
        Assert.Equal((AchReturnDispositions.Review, "R03"), (record.Disposition, record.ReasonCode));
        Assert.Contains("prenote", record.Problem);
        Assert.Equal(AchEntryStatuses.Returned, (await EntriesAsync(loanId)).Single().Status);

        var group = await GroupOfAsync(loanId);
        Assert.Equal((PaymentMethods.PaperBill, (DateOnly?)null), (group.PaymentMethod, group.AchPrenoteDate));
        Assert.Equal(PaymentMethods.PaperBill, (await LoanOfAsync(loanId)).PaymentMethod);

        // The return is on the exceptions list, and nothing was posted or debited.
        var exceptions = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchExceptionService>().ListAsync());
        Assert.Contains(exceptions.Returns, r => r.OriginalTraceNumber == entry.TraceNumber);
        Assert.Empty(await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).ToListAsync()));
    }
}
