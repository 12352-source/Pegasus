using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.Letters;
using Sls.Application.LoanLoad;
using Sls.Application.Reporting;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// Loan Repayment Disclosures (Q-89; docs/02-data-model.md "RepaymentDisclosure"), filled from
/// docs/samples/LoanConversionToRepayTemplate.pdf. Loans: $1,000 at 5%, interest from 2026-10-01, $100 a month from Nov 1.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class DisclosureTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private string LetterFolder => Path.Combine(fixture.PrintFolder, "letters");

    internal static byte[] SampleTemplate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "samples", "LoanConversionToRepayTemplate.pdf");
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException("docs/samples/LoanConversionToRepayTemplate.pdf");
    }

    private sealed record Setup(string LenderCode, string TypeCode, string Ssn, string LastName);

    private async Task<Setup> NewLenderAsync(bool withTemplate = true)
    {
        var s = new Setup(NewCode(), NewCode(), Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(), "Disc" + NewCode()[..5]);
        var templateCode = "RD" + NewCode()[..8];
        if (withTemplate)
            await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>()
                .UploadAsync(templateCode, "Test disclosure", "disclosure.pdf", SampleTemplate(), TemplateUse.RepaymentDisclosure));
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender
            {
                LenderCode = s.LenderCode, LenderName = "Texas Scholarship Board", BorrowerCallCenterPhone = "+15125550100", Website = "https://www.example.org",
                AddressLine1 = "1200 Congress Ave", City = "Austin", StateProvince = "TX", PostalCode = "78701",
            };
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = s.TypeCode, LoanProgramName = "Teacher Scholarship", Lender = lender, MinimumPaymentAmount = 10m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 15m, OnTimePaymentPercent = 90m,
                DisclosureTemplateCode = withTemplate ? templateCode : null,
                DisclosureRepaymentTerms = "You may pay ahead at any time without penalty.", DisclosureNotices = "Questions? Call us.",
            });
            await db.SaveChangesAsync();
        });
        return s;
    }

    private async Task<int> LoadLoanAsync(Setup s)
    {
        var sourceId = "DIS-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Disc " + NewCode(), "DIS"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "DIS",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = s.LenderCode, LoanTypeCode = s.TypeCode, LoanOpenDate = D(10, 1),
                        OriginalPrincipalAmount = 1000m, PrincipalBalance = 1000m, InterestStartDate = D(10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = 100m, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Dee", LastName = s.LastName, DateOfBirth = new(1997, 4, 5), Ssn = s.Ssn,
                            Addresses = [new() { Line1 = "3 Third St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        return await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync());
    }

    private Task<DisclosureRunSummary> RunAsync(DateOnly day) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RunAsync(day, dryRun: false));

    private Task<List<RepaymentDisclosure>> ForAsync(int loanId) => fixture.AsUser(System, (_, db) => db.RepaymentDisclosures.AsNoTracking()
        .Include(d => d.Loans).Where(d => d.Loans.Any(l => l.LoanId == loanId) || d.RequestedLoanId == loanId).OrderBy(d => d.RepaymentDisclosureId).ToListAsync());

    private Task<List<string?>> TermStatusesAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.PaymentTerms.Where(t => t.LoanId == loanId).Select(t => t.DisclosureStatus).ToListAsync());

    [Fact]
    public async Task New_loans_for_one_borrower_share_one_disclosure_with_combined_figures()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        var b = await LoadLoanAsync(s);
        Assert.All(await TermStatusesAsync(a), x => Assert.Equal(DisclosureStatuses.Pending, x));

        var summary = await RunAsync(D(10, 5));
        var d = Assert.Single(await ForAsync(a));
        Assert.Equal(d.RepaymentDisclosureId, Assert.Single(await ForAsync(b)).RepaymentDisclosureId);
        Assert.Contains(summary.Made, m => m.RepaymentDisclosureId == d.RepaymentDisclosureId);
        Assert.Equal((DisclosureReasons.NewLoans, DisclosurePrintStatuses.Ready, D(10, 5)), (d.Reason, d.Status, d.DisclosureDate));
        Assert.Equal([a, b], d.Loans.OrderBy(l => l.Sequence).Select(l => l.LoanId));

        // Amounts are the loans' added up; nothing is owed yet but principal.
        Assert.Equal((2000m, 0m, 2000m), (d.AmountPaidToBorrower, d.InitialFinanceCharges, d.AmountFinanced));
        Assert.Equal(d.Loans.Sum(l => l.TotalOfPayments), d.TotalOfPayments);
        Assert.Equal(d.TotalOfPayments - 2000m, d.FinanceCharge);
        Assert.True(d.FinanceCharge > 0m);
        Assert.InRange(d.AnnualPercentageRate!.Value, 4.9m, 5.1m);
        Assert.Equal((D(11, 1), 11), (d.FirstPaymentDate, d.NumberOfPayments)); // $1,000 at $100 pays off in 11 months

        // A flat 2-page PDF, in the letters folder; the terms are now sent.
        Assert.Empty(BillPdf.FieldNames(d.PdfContent!));
        Assert.Equal(2, BillPdf.PageCount(d.PdfContent!));
        var file = Assert.Single(Directory.GetFiles(LetterFolder, $"*_{d.DocumentId}.pdf"));
        Assert.Equal(d.PdfContent, await File.ReadAllBytesAsync(file));
        if (Environment.GetEnvironmentVariable("SLS_BILL_SAMPLE_DIR") is { Length: > 0 } keep) File.Copy(file, Path.Combine(keep, "sample-disclosure.pdf"), overwrite: true);
        Assert.All(await TermStatusesAsync(a), x => Assert.Equal(DisclosureStatuses.Sent, x));

        // Nothing more to make on a rerun.
        await RunAsync(D(10, 5));
        Assert.Single(await ForAsync(a));
    }

    [Fact]
    public async Task Loans_whose_programs_use_different_templates_get_separate_disclosures()
    {
        // 2026-11-17: the disclosure template belongs to the program, and only loans on the same template share a disclosure.
        var s = await NewLenderAsync();
        var otherType = NewCode();
        var otherTemplate = "RD" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>()
            .UploadAsync(otherTemplate, "Other wording", "other.pdf", SampleTemplate(), TemplateUse.RepaymentDisclosure));
        await fixture.AsUser(System, async db =>
        {
            var first = await db.LoanPrograms.AsNoTracking().SingleAsync(p => p.LoanTypeCode == s.TypeCode);
            db.LoanPrograms.Add(new LoanProgram
            {
                LoanTypeCode = otherType, LoanProgramName = "Other Scholarship", LenderId = first.LenderId, MinimumPaymentAmount = 10m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m, DisclosureTemplateCode = otherTemplate,
            });
            await db.SaveChangesAsync();
        });
        var a = await LoadLoanAsync(s);
        var b = await LoadLoanAsync(s with { TypeCode = otherType });

        await RunAsync(D(10, 5));
        var forA = Assert.Single(await ForAsync(a));
        var forB = Assert.Single(await ForAsync(b));
        Assert.NotEqual(forA.RepaymentDisclosureId, forB.RepaymentDisclosureId);
        Assert.NotEqual(forA.TemplateCode, forB.TemplateCode);
        Assert.Equal([a], forA.Loans.Select(l => l.LoanId));
        Assert.Equal([b], forB.Loans.Select(l => l.LoanId));
    }

    [Fact]
    public async Task Changed_terms_on_a_grouped_loan_send_one_disclosure_for_the_whole_group()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        var b = await LoadLoanAsync(s);
        await RunAsync(D(10, 5)); // the new-loan disclosure
        await fixture.AsUser(System, async (sp, _) =>
        {
            var groups = sp.GetRequiredService<BillingGroupService>();
            var group = await groups.CreateAsync(a, null);
            await groups.AddLoanAsync(group, b);
            return 0;
        });

        await fixture.AsUser(System, async (sp, _) =>
        {
            var terms = sp.GetRequiredService<PaymentTermService>();
            return await terms.SaveAsync(new PaymentTerm
            {
                LoanId = a, ExpectedPaymentAmount = 90m, NumberOfPayments = 12, EffectiveDate = D(11, 5), FirstPaymentDueDate = D(12, 1),
            }, (await terms.GetAsync(a))!.LoanRowVersion);
        });
        await RunAsync(D(11, 6));

        var latest = (await ForAsync(a)).Last();
        Assert.Equal(DisclosureReasons.Terms, latest.Reason);
        Assert.NotNull(latest.BillingGroupId);
        Assert.Equal([a, b], latest.Loans.OrderBy(l => l.Sequence).Select(l => l.LoanId));
        Assert.Equal(latest.RepaymentDisclosureId, (await ForAsync(b)).Last().RepaymentDisclosureId);
    }

    [Fact]
    public async Task Staff_ask_for_one_it_is_made_by_the_next_run_and_asking_twice_is_refused()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        await RunAsync(D(10, 5));

        var id = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RequestAsync(a));
        var ex = await Assert.ThrowsAsync<ValidationException>(() => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RequestAsync(a)));
        Assert.Contains("already been asked for", ex.Message);
        Assert.Equal(DisclosurePrintStatuses.Requested, (await ForAsync(a)).Single(d => d.RepaymentDisclosureId == id).Status);

        await RunAsync(D(10, 6));
        var made = (await ForAsync(a)).Single(d => d.RepaymentDisclosureId == id);
        Assert.Equal((DisclosureReasons.Request, DisclosurePrintStatuses.Ready, D(10, 6)), (made.Reason, made.Status, made.DisclosureDate));
        Assert.Single(made.Loans);
        Assert.NotEmpty(made.PdfContent!);

        // Marked printed, then mailed.
        await fixture.AsUser(System, async (sp, db) =>
        {
            var service = sp.GetRequiredService<DisclosureService>();
            await service.SetStatusAsync(id, made.RowVersion, DisclosurePrintStatuses.Printed);
            return 0;
        });
        Assert.Equal(DisclosurePrintStatuses.Printed, (await ForAsync(a)).Single(d => d.RepaymentDisclosureId == id).Status);
    }

    [Fact]
    public async Task A_deferred_loan_with_no_terms_for_repayment_waits_and_is_not_a_problem()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadLoanAsync(s);
        // Deferred from Dec 1: the loan's only terms (first due Nov 1) were saved before it, so they're history.
        await fixture.AsUser(System, async db =>
        {
            var loan = await db.Loans.SingleAsync(l => l.LoanId == loanId);
            loan.LoanStatus = LoanStatuses.Deferred;
            loan.NextPaymentDueDate = null;
            loan.InterestStartDate = D(12, 1);
            await db.SaveChangesAsync();
        });

        var run = await RunAsync(D(12, 9));

        Assert.DoesNotContain(run.Problems, p => p.Contains("no longer pay it off"));
        Assert.Contains(run.WaitingForTerms, w => w.Contains("no payment terms for repayment"));
        Assert.Empty(await ForAsync(loanId));
        Assert.Equal([DisclosureStatuses.Pending], await TermStatusesAsync(loanId));
    }

    [Fact]
    public async Task Terms_that_no_longer_pay_the_loan_off_still_disclose_with_the_rest_added_to_the_last_payment()
    {
        var s = await NewLenderAsync();
        var loanId = await LoadLoanAsync(s);
        // 12 payments of $80 can't clear $1,000 plus interest: about $60 would be left.
        await fixture.AsUser(System, async db =>
        {
            var term = await db.PaymentTerms.SingleAsync(t => t.LoanId == loanId);
            term.ExpectedPaymentAmount = 80m;
            await db.SaveChangesAsync();
        });

        var run = await RunAsync(D(10, 5));

        var number = await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.LoanId == loanId).Select(l => l.LoanNumber).SingleAsync());
        Assert.DoesNotContain(run.Problems, p => p.Contains(number)); // other tests' loans in the shared database may be listed
        var line = await fixture.AsUser(System, (_, db) => db.RepaymentDisclosureLoans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));
        Assert.True(line.TotalOfPayments > 12 * 80m, $"the last payment carries the rest: {line.TotalOfPayments}");
        Assert.Equal(line.TotalOfPayments - line.AmountFinanced, line.FinanceCharge);
    }

    [Fact]
    public async Task Returned_mail_holds_the_disclosure_and_no_template_leaves_the_terms_pending()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        await fixture.AsUser(System, async db =>
        {
            var personId = await db.LoanParties.Where(p => p.LoanId == a && p.Role == PartyRoles.Borrower).Select(p => p.PersonId).SingleAsync();
            foreach (var address in await db.PersonAddresses.Where(x => x.PersonId == personId).ToListAsync()) address.ReturnedMailCode = ReturnedMailCodes.Returned;
            await db.SaveChangesAsync();
        });
        await RunAsync(D(10, 5));
        var held = Assert.Single(await ForAsync(a));
        Assert.Equal(DisclosurePrintStatuses.Held, held.Status);
        Assert.Contains("returned mail", held.HeldReason);
        Assert.Empty(Directory.Exists(LetterFolder) ? Directory.GetFiles(LetterFolder, $"*_{held.DocumentId}.pdf") : []);

        var noTemplate = await NewLenderAsync(withTemplate: false);
        var c = await LoadLoanAsync(noTemplate);
        var summary = await RunAsync(D(10, 5));
        Assert.Contains(summary.Problems, p => p.Contains("needs a repayment disclosure template"));
        Assert.Empty(await ForAsync(c));
        Assert.All(await TermStatusesAsync(c), x => Assert.Equal(DisclosureStatuses.Pending, x));
    }

    [Fact]
    public async Task The_disclosures_made_report_lists_the_days_disclosures_by_lender_and_reason()
    {
        var s = await NewLenderAsync();
        var a = await LoadLoanAsync(s);
        var b = await LoadLoanAsync(s);
        await RunAsync(D(10, 7));
        var lenderId = await fixture.AsUser(System, (_, db) => db.Lenders.Where(l => l.LenderCode == s.LenderCode).Select(l => l.LenderId).SingleAsync());
        Task<DisclosuresMadeReport> ReportAsync(int user, DateOnly day) =>
            fixture.AsUser(user, (sp, _) => sp.GetRequiredService<DisclosuresMadeReportService>().GetAsync(day, lenderId));

        var report = await ReportAsync(System, D(10, 7));
        var d = Assert.Single(report.Disclosures);
        Assert.Equal((DisclosureReasons.NewLoans, DisclosurePrintStatuses.Ready, 2000m), (d.Reason, d.Status, d.Amounts.AmountFinanced));
        Assert.Equal([a, b], d.Loans.Select(l => l.LoanId));
        Assert.Equal(d.Amounts.TotalOfPayments, d.Loans.Sum(l => l.Amounts.TotalOfPayments));
        Assert.Equal((5m, 1000m), (d.Loans[0].InterestRate, d.Loans[0].PrincipalBalance));
        Assert.StartsWith("RD-", d.DocumentId);
        var line = Assert.Single(report.Summary);
        Assert.Equal((DisclosureReasons.NewLoans, 1, 2, 0), (line.Reason, line.Disclosures, line.Loans, line.Held));
        Assert.Equal(d.Amounts, report.Total.Amounts);
        Assert.Equal(0, report.StillRequested);
        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(DisclosuresMadePdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        Assert.Equal(3, global::System.Text.Encoding.UTF8.GetString(DisclosuresMadeReportService.Csv(report))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        // A staff request waits for the next run: counted as waiting, not on any day's report until it's made.
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RequestAsync(a));
        Assert.Equal(1, (await ReportAsync(System, D(10, 7))).StillRequested);
        Assert.Empty((await ReportAsync(System, D(10, 8))).Disclosures);

        // Someone who can't see the Repayment Disclosures page can't see the report.
        var nobody = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"disc-{Guid.NewGuid():N}@example.test", DisplayName = "No disclosures" };
            user.FieldPermissions.Add(new UserFieldPermission { EntityName = nameof(Loan), FieldName = nameof(Loan.LoanNumber), Access = AccessLevels.Inquiry });
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() => ReportAsync(nobody, D(10, 7)));
    }
}
