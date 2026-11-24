using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Staff re-debit of a returned item (Q-163, decided 2026-11-23): the return rule says Retry, staff ask for it, the nightly job puts it in the next file for the same amount in a
/// batch described RETRY PYMT, never more than the rule's Retries (at most 2), refused when the borrower now owes less. Uses the helpers of <see cref="AchOriginationTests"/>:
/// a $100 debit built Oct 29, posted Oct 30 and returned R01. "Today" is passed in so the tests don't depend on the date they run.
/// </summary>
public partial class AchOriginationTests
{
    private static readonly DateOnly Asked = new(2026, 11, 3);

    private async Task<Posted> ReturnedDebitAsync(string code = "R01", bool noGroup = false)
    {
        var p = await PostedDebitAsync(noGroup: noGroup);
        var result = await LoadAsync("returned.ach", ReturnFile(p, code));
        Assert.Equal(1, result.Returns);
        return p;
    }

    private Task<int> RetryWorkerAsync(bool canAsk = true) => StaffWithAsync(View(nameof(AchReturn), nameof(AchReturn.AchReturnId)),
        canAsk ? Update(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate)) : View(nameof(AchEntry), nameof(AchEntry.RetryRequestedDate)));

    private Task<AchExceptionList> ExceptionsAsync(int staff) => AsStaff(staff, sp => sp.GetRequiredService<AchExceptionService>().ListAsync(Asked));

    private Task AskAsync(int staff, AchRetryRow row, string? note = null) =>
        AsStaff(staff, async sp => { await sp.GetRequiredService<AchExceptionService>().RequestRetryAsync(row.AchEntryId, row.RowVersion, note, Asked); });

    private async Task<AchEntry> EntryByTraceAsync(string trace) => await fixture.AsUser(System, (_, db) => db.AchEntries.AsNoTracking().Include(e => e.AchFile).SingleAsync(e => e.TraceNumber == trace));

    [Fact]
    public async Task A_returned_debit_whose_rule_says_retry_is_listed_and_asking_puts_it_in_the_next_file_as_a_retry_batch_for_the_same_amount()
    {
        var p = await ReturnedDebitAsync();
        var worker = await RetryWorkerAsync();
        var row = Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);
        Assert.Equal(("R01", 100m, 1, (DateOnly?)null), (row.ReasonCode, row.Amount, row.AttemptsLeft, row.RequestedDate));
        Assert.True((await ExceptionsAsync(worker)).CanRetry);

        // Someone who can only look can't ask.
        var looker = await RetryWorkerAsync(canAsk: false);
        Assert.False((await ExceptionsAsync(looker)).CanRetry);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AskAsync(looker, row));

        await AskAsync(worker, row, "Borrower says funds are in now");
        var asked = Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);
        Assert.Equal((Asked, "Borrower says funds are in now"), (asked.RequestedDate, asked.RequestNote));
        await Assert.ThrowsAsync<ValidationException>(() => AskAsync(worker, asked)); // already asked for

        // The nightly job on Nov 3 builds it for Nov 4, in its own batch.
        var summary = await RunAsync(Asked);
        var built = Assert.Single(summary.Files.Where(f => f.LenderCode == p.Setup.LenderCode));
        Assert.Equal((1, 100m, (string?)null), (built.Entries, built.TotalDebit, built.Problem));
        var text = await File.ReadAllTextAsync(Path.Combine(fixture.PrintFolder, "ach", p.Setup.LenderCode, built.FileName), Encoding.ASCII);
        Assert.Empty(NachaFile.Check(text));
        Assert.Equal("RETRY PYMT", text.Split("\r\n").Single(l => l.StartsWith('5')).Substring(53, 10));

        var entries = await EntriesAsync(p.LoanId);
        var retry = Assert.Single(entries, e => e.RetryOfAchEntryId != null);
        Assert.Equal((p.Entry.AchEntryId, 100m, (int?)null, AchEntryStatuses.Built), (retry.RetryOfAchEntryId, retry.Amount, retry.BillingStatementId, retry.Status));
        Assert.NotEqual(p.Entry.TraceNumber, retry.TraceNumber);
        Assert.DoesNotContain((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);

        // It is built once, and it posts as a payment on its day.
        Assert.DoesNotContain((await RunAsync(Asked)).Files, f => f.LenderCode == p.Setup.LenderCode);
        var onTheDay = await RunAsync(D(11, 4));
        Assert.Contains(onTheDay.Posted, x => x.Posted && x.Amount == 100m);
        Assert.Equal(AchEntryStatuses.Posted, (await EntryByTraceAsync(retry.TraceNumber)).Status);
    }

    [Fact]
    public async Task A_returned_debit_of_a_loan_with_no_billing_group_can_be_retried_for_the_loan()
    {
        var p = await ReturnedDebitAsync(noGroup: true);
        Assert.Null(p.Entry.BillingGroupId);
        Assert.Equal(p.LoanId, p.Entry.LoanId);
        var worker = await RetryWorkerAsync();
        var row = Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);
        Assert.Equal(1, row.AttemptsLeft);
        await AskAsync(worker, row);

        var summary = await RunAsync(Asked);
        var built = Assert.Single(summary.Files.Where(f => f.LenderCode == p.Setup.LenderCode));
        Assert.Equal((1, 100m, (string?)null), (built.Entries, built.TotalDebit, built.Problem));
        var retry = Assert.Single(await EntriesAsync(p.LoanId), e => e.RetryOfAchEntryId != null);
        Assert.Equal((p.Entry.AchEntryId, 100m, (int?)null, p.LoanId), (retry.RetryOfAchEntryId, retry.Amount, retry.BillingGroupId, retry.LoanId));
    }

    [Fact]
    public async Task A_retry_that_is_returned_again_is_not_offered_once_the_rules_retries_are_used_up()
    {
        var p = await ReturnedDebitAsync();
        var worker = await RetryWorkerAsync();
        await AskAsync(worker, Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber));
        await RunAsync(Asked);
        await RunAsync(D(11, 4));
        var retry = Assert.Single(await EntriesAsync(p.LoanId), e => e.RetryOfAchEntryId != null);

        var again = new Posted(p.Setup, p.LoanId, retry);
        Assert.Equal(1, (await LoadAsync("returned-again.ach", ReturnFile(again, "R01", returnTrace: "021000020000022"))).Returns);

        var list = await ExceptionsAsync(worker);
        Assert.DoesNotContain(list.Retries, r => r.TraceNumber == retry.TraceNumber);
        var entry = await EntryByTraceAsync(retry.TraceNumber);
        await Assert.ThrowsAsync<ValidationException>(() => AsStaff(worker, sp => sp.GetRequiredService<AchExceptionService>().RequestRetryAsync(entry.AchEntryId, entry.RowVersion, null, Asked)));
    }

    [Fact]
    public async Task A_return_whose_rule_is_not_retry_is_never_offered_for_a_retry()
    {
        var p = await ReturnedDebitAsync("R02"); // account closed: STOPACH
        var worker = await RetryWorkerAsync();
        Assert.DoesNotContain((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);
        var entry = await EntryByTraceAsync(p.Entry.TraceNumber);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => AsStaff(worker, sp => sp.GetRequiredService<AchExceptionService>().RequestRetryAsync(entry.AchEntryId, entry.RowVersion, null, Asked)));
        Assert.Contains("R02", ex.Message);
    }

    [Fact]
    public async Task A_retry_is_refused_when_the_borrower_owes_less_than_the_debit_when_asked_and_when_the_job_runs()
    {
        // When asked.
        var p = await ReturnedDebitAsync();
        var worker = await RetryWorkerAsync();
        var row = Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == p.Entry.TraceNumber);
        await PayDownAsync(p.LoanId, leaving: 40m);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => AskAsync(worker, row));
        Assert.Contains("owes", ex.Message);

        // When the job runs: asked first, then the borrower pays most of it by check.
        var q = await ReturnedDebitAsync();
        var row2 = Assert.Single((await ExceptionsAsync(worker)).Retries, r => r.TraceNumber == q.Entry.TraceNumber);
        await AskAsync(worker, row2);
        await PayDownAsync(q.LoanId, leaving: 40m);
        var summary = await RunAsync(Asked);
        Assert.DoesNotContain(summary.Files, f => f.LenderCode == q.Setup.LenderCode);
        Assert.Contains(summary.Skipped, k => k.LenderCode == q.Setup.LenderCode && k.Why.Contains("owes less"));
        var entry = await EntryByTraceAsync(q.Entry.TraceNumber);
        Assert.Null(entry.RetryRequestedDate);
        Assert.StartsWith("Not sent:", entry.RetryProblem);
        Assert.Single(await EntriesAsync(q.LoanId)); // no retry entry was made
    }

    /// <summary>The borrower pays by check so that only about <paramref name="leaving"/> is still owed on the retry's day.</summary>
    private async Task PayDownAsync(int loanId, decimal leaving)
    {
        var owed = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchOriginationService>().OwedAsync([loanId], D(11, 4)));
        var loan = await LoanOfAsync(loanId);
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, Math.Round(owed!.Value - leaving, 2), D(11, 3), PaymentSources.Check, null));
    }
}
