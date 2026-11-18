using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.Letters;
using Sls.Application.LoanLoad;
using Sls.Application.Reporting;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The nightly deferment run (docs/02-data-model.md, "Deferred loans", Q-131). The loan: $10,000 at 5%, interest from 2026-11-01, deferred
/// until repayment starts 2027-03-02 (the deferment ends 2027-03-01); its type says terms are made 30 days before the end.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class DefermentRunnerTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static DateOnly D(int month, int day) => new(2027, month, day);
    private static readonly DateOnly RepaymentStarts = D(3, 2);

    private async Task<(int LoanId, string Number)> NewLoanAsync(int daysBefore = 30)
    {
        var lenderCode = NewCode();
        var typeCode = NewCode();
        var templateCode = "RD" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>()
            .UploadAsync(templateCode, "Test disclosure", "disclosure.pdf", DisclosureTests.SampleTemplate(), TemplateUse.RepaymentDisclosure));
        var programCode = NewCode();
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender
            {
                LenderCode = lenderCode, LenderName = "Texas Scholarship Board", BorrowerCallCenterPhone = "+15125550100", Website = "https://www.example.org",
                AddressLine1 = "1200 Congress Ave", City = "Austin", StateProvince = "TX", PostalCode = "78701",
            };
            db.AddRange(lender, new DefermentType { DefermentTypeCode = typeCode, Description = "In school", PendingTermsDaysBefore = daysBefore }, new LoanProgram
            {
                LoanTypeCode = programCode, LoanProgramName = "Deferred program", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 5m, OnTimePaymentPercent = 90m, DisclosureTemplateCode = templateCode,
                LoadsIntoDefermentTypeCode = typeCode, AllowedDefermentTypes = [new() { DefermentTypeCode = typeCode }],
            });
            await db.SaveChangesAsync();
        });
        var sourceId = "DEF-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Deferment run " + NewCode(), "DEF"));
            return (await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "DEF",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode, LoanTypeCode = programCode, LoanOpenDate = new(2026, 11, 1),
                        OriginalPrincipalAmount = 10000m, PrincipalBalance = 10000m, InterestStartDate = new(2026, 11, 1), RepaymentTriggerDate = RepaymentStarts,
                        Borrower = new()
                        {
                            FirstName = "Dana", LastName = "Run" + NewCode()[..5], DateOfBirth = new(1999, 4, 5), Ssn = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(),
                            Addresses = [new() { Line1 = "3 Third St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId)).Results[0];
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        return (await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync()), result.LoanNumber!);
    }

    private Task<DefermentRunSummary> RunAsync(string number, DateOnly asOf, bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DefermentRunner>().RunAsync(asOf, dryRun, [number]));

    private Task<Loan> LoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task<List<PaymentTerm>> TermsAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId).OrderBy(t => t.PaymentTermId).ToListAsync());

    private Task<LoanDeferment> DefermentAsync(int loanId) => fixture.AsUser(System, (_, db) => db.LoanDeferments.AsNoTracking().SingleAsync(d => d.LoanId == loanId));

    [Fact]
    public async Task Pending_terms_are_made_the_days_before_the_end_that_the_type_says_and_not_before()
    {
        var (loanId, number) = await NewLoanAsync();

        var early = await RunAsync(number, D(1, 15)); // 30 days before March 2 is Jan 31
        Assert.Empty(early.Actions);
        Assert.Empty(await TermsAsync(loanId));

        var made = await RunAsync(number, D(2, 5));
        var action = Assert.Single(made.Actions);
        Assert.Equal(DefermentRunner.TermsMade, action.Kind);
        var term = Assert.Single(await TermsAsync(loanId));
        Assert.Equal((RepaymentStarts, D(4, 1), DisclosureStatuses.Pending), (term.EffectiveDate, term.FirstPaymentDueDate, term.DisclosureStatus)); // start + days to first payment (30)
        Assert.Equal(120, term.NumberOfPayments); // the program's maximum
        Assert.True(term.ExpectedPaymentAmount >= 50m);
        var loan = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Deferred, null, null), (loan.LoanStatus, loan.NextPaymentDueDate, loan.CurrentPaymentTermId)); // still deferred, terms pending

        Assert.Empty((await RunAsync(number, D(2, 6))).Actions); // never made twice
        Assert.Single(await TermsAsync(loanId));
    }

    [Fact]
    public async Task A_dry_run_saves_nothing()
    {
        var (loanId, number) = await NewLoanAsync();
        var dry = await RunAsync(number, D(3, 2), dryRun: true);
        Assert.Contains(dry.Actions, a => a.Kind == DefermentRunner.TermsMade);
        Assert.Contains(dry.Actions, a => a.Kind == DefermentRunner.RepaymentStarted);
        Assert.Empty(await TermsAsync(loanId));
        Assert.Equal(LoanStatuses.Deferred, (await LoanAsync(loanId)).LoanStatus);
    }

    [Fact]
    public async Task The_disclosure_run_makes_the_disclosure_for_pending_terms_while_the_loan_is_still_deferred()
    {
        var (loanId, number) = await NewLoanAsync();
        await RunAsync(number, D(2, 5));

        var letters = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RunAsync(D(2, 5), dryRun: false));
        var made = letters.Made.Single(d => d.LoanNumbers.Contains(number));
        Assert.Equal(D(4, 1), (await fixture.AsUser(System, (_, db) => db.RepaymentDisclosures.AsNoTracking().SingleAsync(d => d.RepaymentDisclosureId == made.RepaymentDisclosureId))).FirstPaymentDate);
        Assert.Equal(DisclosureStatuses.Sent, Assert.Single(await TermsAsync(loanId)).DisclosureStatus);
        Assert.Equal(LoanStatuses.Deferred, (await LoanAsync(loanId)).LoanStatus);
    }

    [Fact]
    public async Task Repayment_starts_the_day_after_the_deferment_ends_with_a_due_date_and_the_deferment_ended()
    {
        var (loanId, number) = await NewLoanAsync();
        await RunAsync(number, D(2, 5));

        Assert.Empty((await RunAsync(number, D(3, 1))).Actions); // the last day of the deferment: nothing yet
        var started = await RunAsync(number, RepaymentStarts);
        Assert.Equal(DefermentRunner.RepaymentStarted, Assert.Single(started.Actions).Kind);

        var loan = await LoanAsync(loanId);
        var term = Assert.Single(await TermsAsync(loanId));
        Assert.Equal((LoanStatuses.Active, (DateOnly?)D(4, 1), (byte?)1, (int?)term.PaymentTermId), (loan.LoanStatus, loan.NextPaymentDueDate, loan.PaymentDueDay, loan.CurrentPaymentTermId));
        Assert.Equal((RepaymentStarts, 0m), (loan.LoanStatusDate.AddMonths(0), loan.PartialPaymentAmount));
        var deferment = await DefermentAsync(loanId);
        Assert.Equal((DefermentStatuses.Ended, (DateOnly?)D(3, 1)), (deferment.Status, deferment.EndDate));
        Assert.Empty((await RunAsync(number, D(3, 3))).Actions); // done: not an open deferment any more
    }

    [Fact]
    public async Task With_zero_days_before_the_terms_and_repayment_start_the_same_night()
    {
        var (loanId, number) = await NewLoanAsync(daysBefore: 0);
        var run = await RunAsync(number, RepaymentStarts);
        Assert.Equal([DefermentRunner.TermsMade, DefermentRunner.RepaymentStarted], run.Actions.Select(a => a.Kind));
        Assert.Equal(LoanStatuses.Active, (await LoanAsync(loanId)).LoanStatus);
    }

    [Fact]
    public async Task Terms_that_need_review_keep_the_loan_deferred_until_staff_save_terms_that_make_the_disclosure()
    {
        var (loanId, number) = await NewLoanAsync();
        // Terms the search couldn't settle: made without a disclosure.
        await fixture.AsUser(System, async db =>
        {
            db.PaymentTerms.Add(new PaymentTerm { LoanId = loanId, ExpectedPaymentAmount = 50m, NumberOfPayments = 120, EffectiveDate = RepaymentStarts, FirstPaymentDueDate = D(4, 1) });
            await db.SaveChangesAsync();
        });

        var run = await RunAsync(number, D(3, 5)); // past the start date
        Assert.Equal(DefermentRunner.NeedsReview, Assert.Single(run.Actions).Kind);
        Assert.Equal(LoanStatuses.Deferred, (await LoanAsync(loanId)).LoanStatus);
        var report = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DeferredLoansReportService>().GetAsync());
        var row = report.Single(r => r.LoanNumber == number);
        Assert.Equal((DeferredLoansReportService.NeedsReview, true), (row.State, row.NeedsAttention));

        // Staff review and save the terms on the deferred loan: the disclosure is queued, the loan stays deferred.
        var loan = await LoanAsync(loanId);
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentTermService>().SaveAsync(
            new PaymentTerm { LoanId = loanId, ExpectedPaymentAmount = 125m, NumberOfPayments = 100, EffectiveDate = RepaymentStarts, FirstPaymentDueDate = D(4, 1) }, loan.RowVersion));
        var terms = await TermsAsync(loanId);
        Assert.Equal([null, DisclosureStatuses.Pending], terms.Select(t => t.DisclosureStatus));
        var afterSave = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Deferred, (DateOnly?)null), (afterSave.LoanStatus, afterSave.NextPaymentDueDate));

        var started = await RunAsync(number, D(3, 6));
        Assert.Equal(DefermentRunner.RepaymentStarted, Assert.Single(started.Actions).Kind);
        var active = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Active, (DateOnly?)D(4, 1), (int?)terms[1].PaymentTermId), (active.LoanStatus, active.NextPaymentDueDate, active.CurrentPaymentTermId));
    }

    [Fact]
    public async Task The_deferred_loans_report_shows_what_each_loan_is_waiting_for()
    {
        var (loanId, number) = await NewLoanAsync();
        string StateOf(List<DeferredLoanRow> rows) => rows.Single(r => r.LoanNumber == number).State;
        Task<List<DeferredLoanRow>> Report() => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DeferredLoansReportService>().GetAsync());

        Assert.Equal(DeferredLoansReportService.WaitingForTerms, StateOf(await Report()));
        await RunAsync(number, D(2, 5));
        Assert.Equal(DeferredLoansReportService.DisclosureQueued, StateOf(await Report()));
        await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<DisclosureService>().RunAsync(D(2, 5), dryRun: false));
        Assert.Equal(DeferredLoansReportService.DisclosureSent, StateOf(await Report()));
        await RunAsync(number, RepaymentStarts);
        Assert.DoesNotContain(await Report(), r => r.LoanNumber == number); // active now
        Assert.Equal(LoanStatuses.Active, (await LoanAsync(loanId)).LoanStatus);
    }
}
