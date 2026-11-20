using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.Reporting;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Monthly bills (Q-97, Q-98; docs/02-data-model.md "BillingStatement"), filled from docs/samples/InstallmentBillTemplate.pdf.
/// Loans: $1,000 at 5%, interest from 2026-10-01, so due on the 1st from Nov 1; $100 a month; bills made 21 days ahead.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class BillingTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>The sample template, found by walking up from the test's folder to the repository.</summary>
    internal static byte[] SampleTemplate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "samples", "InstallmentBillTemplate.pdf");
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException("docs/samples/InstallmentBillTemplate.pdf");
    }

    private sealed record Setup(string LenderCode, string TypeCode, string Ssn, string LastName);

    /// <summary>A lender ready to bill (template, payment address, website), a program and a borrower.</summary>
    private async Task<Setup> NewLenderAsync(bool billingReady = true)
    {
        var s = new Setup(NewCode(), NewCode(), Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(), "Bill" + NewCode()[..5]);
        var templateCode = "BILL" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>().UploadAsync(templateCode, "Test bill", "bill.pdf", SampleTemplate()));
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender
            {
                LenderCode = s.LenderCode, LenderName = "Texas Scholarship Board", AchRateDiscount = 0.25m, BorrowerCallCenterPhone = "+15125550100",
                Website = "https://www.example.org", BillReferenceCode = "LOCKBOX 4471",
            };
            if (billingReady)
                (lender.BillTemplateCode, lender.PaymentAddressLine1, lender.PaymentCity, lender.PaymentStateProvince, lender.PaymentPostalCode) =
                    (templateCode, "PO Box 12345", "Austin", "TX", "78711");
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = s.TypeCode, LoanProgramName = "Teacher Scholarship", Lender = lender, MinimumPaymentAmount = 10m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, ZeroRateAllowed = true,
                DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m, AchDebitDaysBeforeDue = 3,
            });
            await db.SaveChangesAsync();
        });
        return s;
    }

    private async Task<int> LoadLoanAsync(Setup s, decimal principal = 1000m, decimal payment = 100m)
    {
        var sourceId = "BIL-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Bill " + NewCode(), "BIL"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "BIL",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = s.LenderCode, LoanTypeCode = s.TypeCode, LoanOpenDate = D(10, 1),
                        OriginalPrincipalAmount = principal, PrincipalBalance = principal, InterestStartDate = D(10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Bea", MiddleInitial = "Q", LastName = s.LastName, GenerationCode = "J", DateOfBirth = new(1997, 4, 5), Ssn = s.Ssn,
                            Addresses = [new() { Line1 = "3 Third St", Line2 = "Apt 4", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        return await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync());
    }

    private Task<BillingRunSummary> RunAsync(DateOnly billed, bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RunAsync(billed, dryRun));

    private Task<List<BillingStatement>> BillsForAsync(int loanId) => fixture.AsUser(System, (_, db) => db.BillingStatements.AsNoTracking()
        .Include(b => b.Loans).Where(b => b.Loans.Any(l => l.LoanId == loanId)).OrderBy(b => b.BillingStatementId).ToListAsync());

    private Task PostAsync(int loanId, decimal amount, DateOnly effective) => fixture.AsUser(System, async (sp, db) =>
    {
        var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId);
        return await sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, effective, PaymentSources.Check);
    });

    [Fact]
    public async Task A_bill_is_made_21_days_before_the_due_date_once_and_written_to_the_print_folder()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadLoanAsync(s);

        await RunAsync(D(10, 10)); // 22 days before Nov 1: too early
        Assert.Empty(await BillsForAsync(loanId));

        var summary = await RunAsync(D(10, 11));
        var bill = Assert.Single(await BillsForAsync(loanId));
        Assert.Contains(summary.Made, m => m.BillingStatementId == bill.BillingStatementId);
        Assert.Equal((D(11, 1), D(10, 11), BillTypes.Paper, 0m, 100m, 0m, 100m, BillPrintStatuses.Ready),
            (bill.DueDate, bill.BilledDate, bill.BillType, bill.AmountPastDue, bill.CurrentDue, bill.LateFeesDue, bill.TotalDue, bill.PrintStatus));
        var row = Assert.Single(bill.Loans);
        Assert.Equal((100m, 1000m, 5m, (byte)1), (row.Installment, row.PrincipalBalance, row.InterestRate, row.Sequence));

        // The PDF is flat (no form fields left), has the template's 2 pages, and is in the print folder.
        Assert.Empty(BillPdf.FieldNames(bill.PdfContent));
        Assert.Equal(2, BillPdf.PageCount(bill.PdfContent));
        var file = Assert.Single(Directory.GetFiles(fixture.PrintFolder, $"*_{bill.BillingStatementId}.pdf"));
        Assert.Equal(bill.PdfContent, await File.ReadAllBytesAsync(file));
        if (Environment.GetEnvironmentVariable("SLS_BILL_SAMPLE_DIR") is { Length: > 0 } keep) File.Copy(file, Path.Combine(keep, "sample-bill.pdf"), overwrite: true);

        // Running again, or a later night, makes nothing new for the same due date.
        await RunAsync(D(10, 11));
        await RunAsync(D(10, 20));
        Assert.Single(await BillsForAsync(loanId));
    }

    [Fact]
    public async Task Paid_ahead_owes_nothing_behind_owes_the_missed_payment_too_and_the_summary_covers_since_the_last_bill()
    {
        var s = await NewLenderAsync();
        var ahead = await LoadLoanAsync(s);
        var behind = await LoadLoanAsync(s);
        // Loans for the same borrower are grouped (and billed) together; these two are billed separately.
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingGroupService>().CreateAsync(behind, null));
        await RunAsync(D(10, 11)); // the Nov 1 bills

        await PostAsync(ahead, 200m, D(10, 15)); // pays Nov and Dec: next due Jan 1
        await RunAsync(D(11, 10));               // the Dec 1 bills

        var aheadBill = (await BillsForAsync(ahead)).Last();
        Assert.Equal((D(12, 1), 0m, 0m, 0m), (aheadBill.DueDate, aheadBill.AmountPastDue, aheadBill.CurrentDue, aheadBill.TotalDue));
        Assert.Equal((D(10, 12), 200m, D(10, 15)), (aheadBill.PeriodStartDate, aheadBill.PaymentsReceived, aheadBill.LastPaymentDate)); // the day after the Oct 11 bill
        Assert.Equal(D(1, 1).AddYears(1), aheadBill.Loans.Single().NextPaymentDueDate);

        var behindBill = (await BillsForAsync(behind)).Last();
        Assert.Equal((D(12, 1), 100m, 100m, 200m, 0m), (behindBill.DueDate, behindBill.AmountPastDue, behindBill.CurrentDue, behindBill.TotalDue, behindBill.PaymentsReceived));
    }

    [Fact]
    public async Task Returned_payment_and_skip_tracing_fees_owed_are_in_the_bills_fees_and_total()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadLoanAsync(s);
        await fixture.AsUser(System, async db =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == loanId);
            (loan.ReturnedFeeAssessed, loan.ReturnedFeeWaived, loan.SkipTraceFeeAssessed) = (25m, 5m, 10m); // owes 20 + 10
            await db.SaveChangesAsync();
        });
        await RunAsync(D(10, 11));
        var bill = Assert.Single(await BillsForAsync(loanId));
        Assert.Equal((30m, 100m, 130m), (bill.LateFeesDue, bill.CurrentDue, bill.TotalDue));
    }

    [Fact]
    public async Task A_billing_group_gets_one_bill_and_an_ach_group_shows_the_debit()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        var b = await LoadLoanAsync(s, principal: 500m, payment: 50m);
        var groupId = await fixture.AsUser(System, async (sp, _) =>
        {
            var groups = sp.GetRequiredService<BillingGroupService>();
            var id = await groups.CreateAsync(a, null);
            await groups.AddLoanAsync(id, b);
            var group = await sp.GetRequiredService<Sls.Infrastructure.SlsDbContext>().BillingGroups.AsNoTracking().SingleAsync(g => g.BillingGroupId == id);
            await groups.SignUpAchAsync(id, group.RowVersion, "021000021", "123456789");
            return id;
        });

        await RunAsync(D(10, 11));
        var bill = Assert.Single(await BillsForAsync(a));
        Assert.Equal(bill.BillingStatementId, Assert.Single(await BillsForAsync(b)).BillingStatementId);
        Assert.Equal((groupId, BillTypes.Ach, D(10, 29), 150m), (bill.BillingGroupId, bill.BillType, bill.AchDebitDate, bill.TotalDue)); // debited 3 days before
        Assert.Equal([a, b], bill.Loans.OrderBy(l => l.Sequence).Select(l => l.LoanId));
    }

    [Fact]
    public async Task A_group_payment_is_split_by_what_each_loan_was_billed_and_by_scheduled_payment_before_any_bill()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);                                 // $100 a month
        var b = await LoadLoanAsync(s, principal: 500m, payment: 50m);  // $50 a month
        var groupId = (await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == a))).BillingGroupId!.Value; // both are in group 50
        Task<List<GroupPieceView>> Preview(decimal amount, DateOnly day) =>
            fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingGroupService>().PreviewPaymentAsync(groupId, amount, day, null));

        // No bill yet: by scheduled payment, 2 : 1.
        Assert.Equal([60m, 30m], (await Preview(90m, D(10, 5))).Select(p => p.Amount));

        await PostAsync(a, 60m, D(10, 6)); // A pays only part of its $100, so its bill asks for less than its scheduled payment
        await RunAsync(D(10, 11));
        var bill = Assert.Single(await BillsForAsync(a));
        var due = bill.Loans.OrderBy(l => l.Sequence).Select(l => l.TotalDue).ToList();
        Assert.Equal([40m, 50m], due);

        // From the bill on: by what was billed, 40 : 50. Before it was made, still by scheduled payment.
        Assert.Equal([40m, 50m], (await Preview(90m, D(10, 15))).Select(p => p.Amount));
        Assert.Equal([60m, 30m], (await Preview(90m, D(10, 10))).Select(p => p.Amount));
        var detail = (await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingGroupService>().GetAsync(groupId)))!;
        Assert.All(detail.Loans, l => Assert.True(l.FromBill));
    }

    [Fact]
    public async Task Returned_mail_holds_the_bill_and_re_making_it_replaces_the_old_one()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadLoanAsync(s);
        await fixture.AsUser(System, db => db.PersonAddresses.Where(x => x.Person.LoanParties.Any(p => p.LoanId == loanId))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ReturnedMailCode, ReturnedMailCodes.Returned)));

        await RunAsync(D(10, 11));
        var held = Assert.Single(await BillsForAsync(loanId));
        Assert.Equal(BillPrintStatuses.Held, held.PrintStatus);
        Assert.Contains("returned mail", held.HeldReason);
        Assert.Empty(Directory.Exists(fixture.PrintFolder) ? Directory.GetFiles(fixture.PrintFolder, $"*_{held.BillingStatementId}.pdf") : []);

        // The address is fixed, then the bill is re-made: a new READY bill for the same due date, the old one replaced.
        await fixture.AsUser(System, db => db.PersonAddresses.Where(x => x.Person.LoanParties.Any(p => p.LoanId == loanId))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ReturnedMailCode, ReturnedMailCodes.None)));
        var newId = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillingService>().RemakeAsync(held.BillingStatementId, held.RowVersion));
        var bills = await BillsForAsync(loanId);
        Assert.Equal([(held.BillingStatementId, BillPrintStatuses.Replaced), (newId, BillPrintStatuses.Ready)], bills.Select(x => (x.BillingStatementId, x.PrintStatus)));
        Assert.Equal((held.BillingStatementId, D(11, 1)), (bills[1].ReplacesBillingStatementId, bills[1].DueDate));
        await RunAsync(D(10, 12));
        Assert.Equal(2, (await BillsForAsync(loanId)).Count); // still billed once for Nov 1
    }

    [Fact]
    public async Task The_bills_made_report_lists_the_days_bills_by_lender_and_type_for_staff_who_can_see_bills()
    {
        var s = await NewLenderAsync();
        var ready = await LoadLoanAsync(s);
        var held = await LoadLoanAsync(s with { Ssn = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString() }, payment: 150m);
        await fixture.AsUser(System, db => db.PersonAddresses.Where(x => x.Person.LoanParties.Any(p => p.LoanId == held))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ReturnedMailCode, ReturnedMailCodes.Returned)));
        await RunAsync(D(10, 11));
        var lenderId = await fixture.AsUser(System, (_, db) => db.Lenders.Where(l => l.LenderCode == s.LenderCode).Select(l => l.LenderId).SingleAsync());

        var report = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillsMadeReportService>().GetAsync(D(10, 11), lenderId));
        Assert.Equal(2, report.Bills.Count);
        var line = Assert.Single(report.Summary);
        Assert.Equal((BillTypes.Paper, 2, 2, 1, 250m), (line.BillType, line.Bills, line.Loans, line.Held, line.Amounts.TotalDue));
        Assert.Equal(250m, report.Total.Amounts.TotalDue);
        var heldBill = Assert.Single(report.Bills, b => b.PrintStatus == BillPrintStatuses.Held);
        Assert.Equal((150m, 150m), (Assert.Single(heldBill.Loans).Installment, heldBill.Amounts.CurrentDue));
        Assert.Contains("returned mail", heldBill.HeldReason);
        Assert.Contains(report.Bills, b => b.Loans.Any(l => l.LoanId == ready));
        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(BillsMadePdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        Assert.Equal(3, global::System.Text.Encoding.UTF8.GetString(BillsMadeReportService.Csv(report)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        // Another day has none; someone who can't see bills can't see the report.
        Assert.Empty((await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<BillsMadeReportService>().GetAsync(D(10, 12), lenderId))).Bills);
        var nobody = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"bills-{Guid.NewGuid():N}@example.test", DisplayName = "No bills" };
            user.FieldPermissions.Add(new UserFieldPermission { EntityName = nameof(Loan), FieldName = nameof(Loan.LoanNumber), Access = AccessLevels.Inquiry });
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() =>
            fixture.AsUser(nobody, (sp, _) => sp.GetRequiredService<BillsMadeReportService>().GetAsync(D(10, 11), lenderId)));
    }

    [Fact]
    public async Task A_lender_without_billing_setup_or_a_9_loan_bill_on_a_template_without_page_numbers_is_reported_not_made()
    {
        var notReady = await NewLenderAsync(billingReady: false);
        var loanId = await LoadLoanAsync(notReady);
        var summary = await RunAsync(D(10, 11));
        Assert.Contains(summary.Problems, p => p.Contains(notReady.LenderCode) && p.Contains("bill template"));
        Assert.Empty(await BillsForAsync(loanId));

        var s = await NewLenderAsync();
        var loans = new List<int>();
        for (var i = 0; i < 9; i++) loans.Add(await LoadLoanAsync(s, principal: 200m, payment: 20m));
        await fixture.AsUser(System, async (sp, _) =>
        {
            var groups = sp.GetRequiredService<BillingGroupService>();
            var id = await groups.CreateAsync(loans[0], null);
            foreach (var l in loans.Skip(1)) await groups.AddLoanAsync(id, l);
            return id;
        });
        summary = await RunAsync(D(10, 11));
        Assert.Contains(summary.Problems, p => p.Contains("9 loans") && p.Contains("Bill.Statement.PageNumber"));
        Assert.Empty(await BillsForAsync(loans[0]));
    }

    [Fact]
    public async Task A_template_with_unknown_field_names_is_refused()
    {
        // The Cash / Non-Cash report PDF has no form fields at all, so it's missing the required ones.
        var ex = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, (sp, _) =>
            sp.GetRequiredService<BillTemplateService>().UploadAsync("BADBILL", null, "x.pdf", BlankPdf())));
        Assert.Contains("needs these fields", ex.Message);
        Assert.Contains("Bill.Account.Number", ex.Message);
        var notPdf = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, (sp, _) =>
            sp.GetRequiredService<BillTemplateService>().UploadAsync("BADBILL", null, "x.pdf", "not a pdf"u8.ToArray())));
        Assert.Contains("isn't a PDF", notPdf.Message);
    }

    private static byte[] BlankPdf()
    {
        using var doc = new PdfSharp.Pdf.PdfDocument();
        doc.AddPage();
        using var stream = new MemoryStream();
        doc.Save(stream);
        return stream.ToArray();
    }
}
