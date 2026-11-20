using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Ach;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// The nightly ACH job (R-109 – R-111): an ACH loan's bill becomes one debit entry in the lender's Nacha file, written to the outbound folder, and the debit
/// is posted as a payment on its effective date. Loan: $1,000 at 5%, interest from 2026-10-01, first due 2026-11-01 (a Sunday), $100 a month.
/// </summary>
[Collection(DatabaseCollection.Name)]
public partial class AchOriginationTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private sealed record Setup(string LenderCode, string TypeCode, string Ssn, string LastName);

    private async Task<Setup> NewLenderAsync(bool achReady = true, bool balanced = false)
    {
        var s = new Setup(NewCode(), NewCode(), Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(), "Ach" + NewCode()[..5]);
        var templateCode = "BILL" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>().UploadAsync(templateCode, "Test bill", "bill.pdf", BillingTests.SampleTemplate()));
        await fixture.AsUser(System, async (sp, db) =>
        {
            var lender = new Lender
            {
                LenderCode = s.LenderCode, LenderName = "Texas Scholarship Board", AchRateDiscount = 0m, BorrowerCallCenterPhone = "+15125550100", Website = "https://www.example.org",
                BillReferenceCode = "LOCKBOX 4471", BillTemplateCode = templateCode, PaymentAddressLine1 = "PO Box 12345", PaymentCity = "Austin", PaymentStateProvince = "TX", PaymentPostalCode = "78711",
            };
            if (achReady)
            {
                (lender.AchImmediateDestination, lender.AchImmediateDestinationName, lender.AchImmediateOrigin, lender.AchImmediateOriginName) = ("091000019", "TEST BANK", "1234567890", "TEXAS SCHOLARSHIP");
                (lender.AchOriginatingDfiId, lender.AchCompanyName, lender.AchCompanyId, lender.AchCompanyEntryDescription) = ("09100001", "TX SCHOLARSHIP", s.LenderCode, "LOAN PYMT");
            }
            if (balanced)
            {
                (lender.AchBalancedFile, lender.AchServiceClassCode) = (true, AchServiceClasses.Mixed);
                lender.AchRoutingNumber = "021000021";
                lender.AchAccountNumber = sp.GetRequiredService<ISensitiveDataProtector>().Protect("555667788");
            }
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = s.TypeCode, LoanProgramName = "Teacher Scholarship", Lender = lender, MinimumPaymentAmount = 10m, MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed,
                FixedInterestRate = 5m, ZeroRateAllowed = true, DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m, AchDebitDaysBeforeDue = 0,
            });
            await db.SaveChangesAsync();
            return 0;
        });
        return s;
    }

    private async Task<int> LoadAchLoanAsync(Setup s, string accountType = BankAccountTypes.Savings, decimal principal = 1000m, decimal payment = 100m)
    {
        var sourceId = "ACH-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Ach " + NewCode(), "ACH"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "ACH",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = s.LenderCode, LoanTypeCode = s.TypeCode, LoanOpenDate = D(10, 1), OriginalPrincipalAmount = principal, PrincipalBalance = principal,
                        InterestStartDate = D(10, 1), PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Ann", LastName = s.LastName, DateOfBirth = new(1997, 4, 5), Ssn = s.Ssn,
                            Addresses = [new() { Line1 = "3 Third St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        var loan = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == sourceId));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<LoanService>().SignUpAchAsync(loan.LoanId, loan.RowVersion, "021000021", "123456789", accountType); return 0; });
        return loan.LoanId;
    }

    private Task BillAsync(DateOnly day) => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RunAsync(day, false));

    private Task<AchBuildSummary> RunAsync(DateOnly day, bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<AchOriginationService>().RunAsync(day, dryRun));

    // Billing puts every loan in a billing group, so its debit is a group entry (R-41); an entry is found by the loan's group.
    private Task<List<AchEntry>> EntriesAsync(int loanId) => fixture.AsUser(System, async (_, db) =>
    {
        var groupId = await db.Loans.Where(l => l.LoanId == loanId).Select(l => l.BillingGroupId).SingleAsync();
        return await db.AchEntries.AsNoTracking().Include(e => e.AchFile).Where(e => e.LoanId == loanId || (groupId != null && e.BillingGroupId == groupId)).OrderBy(e => e.AchEntryId).ToListAsync();
    });

    [Fact]
    public async Task An_ach_bill_becomes_one_debit_entry_in_a_checked_file_in_the_outbound_folder_and_is_not_built_twice()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11)); // bills the Nov 1 due date; it is a Sunday, so the debit date is Friday Oct 30 (Q-74, proposed)
        var bill = await fixture.AsUser(System, (_, db) => db.BillingStatements.AsNoTracking().SingleAsync(b => b.Loans.Any(l => l.LoanId == loanId)));
        Assert.Equal((BillTypes.Ach, D(10, 30)), (bill.BillType, bill.AchDebitDate));

        // Run on the 29th: the file is for the next banking day, the 30th. Nothing is posted yet.
        var summary = await RunAsync(D(10, 29));
        Assert.Equal(D(10, 30), summary.EffectiveEntryDate);
        Assert.True(summary.Files.Any(f => f.LenderCode == s.LenderCode), "Skipped: " + string.Join(" | ", summary.Skipped.Select(k => $"{k.LenderCode} {k.What}: {k.Why}")));
        var built = Assert.Single(summary.Files.Where(f => f.LenderCode == s.LenderCode));
        Assert.Equal((1, 100m, (string?)null), (built.Entries, built.TotalDebit, built.Problem));
        Assert.Equal($"{s.LenderCode}_ACH_20261029_A.ach", built.FileName);

        var entry = Assert.Single(await EntriesAsync(loanId));
        Assert.Equal((AchTransactionCodes.SavingsDebit, 100m, AchEntryClasses.Ppd, AchEntryStatuses.Built, (int?)bill.BillingStatementId),
            (entry.TransactionCode, entry.Amount, entry.EntryClass, entry.Status, entry.BillingStatementId));
        Assert.StartsWith("09100001", entry.TraceNumber);
        Assert.Equal(15, entry.TraceNumber.Length);
        Assert.Null(entry.GroupPaymentId);

        // The file in the folder is the file in the database, and it passes its own checks.
        var path = Path.Combine(fixture.PrintFolder, "ach", s.LenderCode, built.FileName);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        var text = await File.ReadAllTextAsync(path, Encoding.ASCII);
        Assert.Empty(NachaFile.Check(text));
        var stored = await fixture.AsUser(System, (_, db) => db.AchFiles.AsNoTracking().SingleAsync(f => f.AchFileId == built.AchFileId));
        Assert.Equal(text, await fixture.AsUser(System, (sp, _) => Task.FromResult(sp.GetRequiredService<ISensitiveDataProtector>().Unprotect(stored.Content))));
        var line = text.Split("\r\n").Single(l => l.StartsWith('6'));
        Assert.Equal(("37", "02100002", "0000010000"), (line.Substring(1, 2), line.Substring(3, 8), line.Substring(29, 10))); // savings debit, $100.00
        Assert.Contains("123456789", line.Substring(12, 17)); // the account, in the file only
        Assert.Equal(entry.TraceNumber, line.Substring(79, 15));

        // Running again, or the next night, builds nothing for the same bill.
        var again = await RunAsync(D(10, 29));
        Assert.DoesNotContain(again.Files, f => f.LenderCode == s.LenderCode);
        Assert.Single(await EntriesAsync(loanId));
    }

    [Fact]
    public async Task The_debit_is_posted_as_an_ach_payment_on_its_effective_date_and_only_once()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29));

        await RunAsync(D(10, 29)); // not yet its date
        Assert.Null((await EntriesAsync(loanId)).Single().GroupPaymentId);

        var onTheDay = await RunAsync(D(10, 30));
        Assert.Contains(onTheDay.Posted, p => p.Posted && p.Amount == 100m && p.EffectiveDate == D(10, 30));
        var entry = (await EntriesAsync(loanId)).Single();
        Assert.Equal(AchEntryStatuses.Posted, entry.Status);
        Assert.NotNull(entry.GroupPaymentId);
        var payment = await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().SingleAsync(p => p.LoanId == loanId && p.GroupPaymentId == entry.GroupPaymentId));
        Assert.Equal((PaymentSources.Ach, 100m, D(10, 30), false), (payment.PaymentSource, payment.TotalAmount, payment.EffectiveDate, payment.IsReversed));

        await RunAsync(D(10, 31));
        Assert.Single(await fixture.AsUser(System, (_, db) => db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).ToListAsync()));
    }

    [Fact]
    public async Task A_lender_without_its_nacha_settings_is_listed_not_built_and_a_dry_run_saves_nothing()
    {
        var s = await NewLenderAsync(achReady: false);
        var loanId = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        var summary = await RunAsync(D(10, 29));
        Assert.Contains(summary.Skipped, k => k.LenderCode == s.LenderCode && k.Why.Contains("NACHA settings are missing"));
        Assert.Empty(await EntriesAsync(loanId));

        var ready = await NewLenderAsync();
        var readyLoan = await LoadAchLoanAsync(ready);
        await BillAsync(D(10, 11));
        var dry = await RunAsync(D(10, 29), dryRun: true);
        Assert.Contains(dry.Files, f => f.LenderCode == ready.LenderCode && f.Entries == 1 && f.AchFileId == 0);
        Assert.Empty(await EntriesAsync(readyLoan));
        Assert.False(Directory.Exists(Path.Combine(fixture.PrintFolder, "ach", ready.LenderCode)));
    }

    [Fact]
    public async Task A_balanced_file_adds_the_offsetting_credit_and_a_loan_that_left_ach_is_not_debited()
    {
        var s = await NewLenderAsync(balanced: true);
        var onAch = await LoadAchLoanAsync(s, BankAccountTypes.Checking);
        var left = await LoadAchLoanAsync(s);
        await BillAsync(D(10, 11));
        var leaving = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == left));
        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<LoanService>().LeaveAchAsync(leaving.LoanId, leaving.RowVersion); return 0; });

        var summary = await RunAsync(D(10, 29));
        Assert.True(summary.Files.Any(f => f.LenderCode == s.LenderCode), "Skipped: " + string.Join(" | ", summary.Skipped.Select(k => $"{k.LenderCode} {k.What}: {k.Why}")));
        var built = Assert.Single(summary.Files.Where(f => f.LenderCode == s.LenderCode));
        Assert.Contains(summary.Skipped, k => k.LenderCode == s.LenderCode && k.Why.Contains("no longer on ACH"));
        var text = await File.ReadAllTextAsync(Path.Combine(fixture.PrintFolder, "ach", s.LenderCode, built.FileName), Encoding.ASCII);
        Assert.Empty(NachaFile.Check(text));
        var entries = text.Split("\r\n").Where(l => l.StartsWith('6')).ToList();
        Assert.Equal(2, entries.Count); // the debit and the offsetting credit
        Assert.Equal(("27", "22"), (entries[0].Substring(1, 2), entries[1].Substring(1, 2)));
        Assert.Equal("0000010000", entries[1].Substring(29, 10));
        Assert.Equal("200", text.Split("\r\n").First(l => l.StartsWith('5')).Substring(1, 3));
        Assert.Single(await EntriesAsync(onAch));
        Assert.Empty(await EntriesAsync(left));
    }

    [Fact]
    public async Task A_debit_cannot_be_more_than_is_owed_and_an_old_bill_is_listed_not_debited_late()
    {
        var s = await NewLenderAsync();
        var small = await LoadAchLoanAsync(s, principal: 50m, payment: 100m); // a $50 loan with a $100 payment: the debit is cut to what is owed
        await BillAsync(D(10, 11));
        await RunAsync(D(10, 29));
        var entry = Assert.Single(await EntriesAsync(small));
        Assert.True(entry.Amount < 100m, $"The debit was ${entry.Amount}");
        Assert.True(entry.Amount > 50m);

        var old = await NewLenderAsync();
        var oldLoan = await LoadAchLoanAsync(old);
        await BillAsync(D(10, 11));
        var late = await RunAsync(D(11, 20)); // 21 days after the debit date: well past the catch-up window
        Assert.Contains(late.Skipped, k => k.LenderCode == old.LenderCode && k.Why.Contains("not debited late"));
        Assert.Empty(await EntriesAsync(oldLoan));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "0")]
    [InlineData(35, "9")]
    public void The_file_id_modifier_runs_A_to_Z_then_0_to_9(int filesMadeToday, string expected) =>
        Assert.Equal(expected, AchOriginationService.ModifierFor(filesMadeToday));

    [Fact]
    public void A_37th_file_in_a_day_is_refused() => Assert.Throws<ValidationException>(() => AchOriginationService.ModifierFor(36));
}
