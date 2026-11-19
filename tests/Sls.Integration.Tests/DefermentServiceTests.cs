using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Billing;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Mail;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>
/// Putting a loan in repayment into deferment, moving or ending a deferment, the repayment notice email, and resuming with the program's maximum
/// counted over the life of the loan (docs/02-data-model.md, "Deferments after repayment has begun"; R-80, Q-133, Q-147).
/// The loan: $10,000 at 5% from 2026-09-15, first payment due 2026-10-15, two payments made, so it is paid through 2026-11-15 and next due 2026-12-15.
/// </summary>
[Collection(DatabaseCollection.Name)]
public partial class DefermentServiceTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static DateOnly D(int month, int day) => new(2027, month, day);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed class FakeEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public bool Fail { get; set; }

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            if (Fail) return Task.FromResult(EmailSendResult.Failed("The mail server couldn't be reached."));
            Sent.Add(message);
            return Task.FromResult(EmailSendResult.Ok);
        }
    }

    private sealed record Setup(string LenderCode, string ProgramCode, string TypeCode, string RestrictedCode, string? EmailTemplate);

    private async Task<Setup> NewProgramAsync(bool loadsDeferred = false, bool withEmail = false, bool billing = false)
    {
        var s = new Setup(NewCode(), NewCode(), NewCode(), NewCode(), withEmail ? "RN" + NewCode()[..8] : null);
        var disclosure = "RD" + NewCode()[..8];
        await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>()
            .UploadAsync(disclosure, "Test disclosure", "disclosure.pdf", DisclosureTests.SampleTemplate(), TemplateUse.RepaymentDisclosure));
        if (s.EmailTemplate is not null)
                await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<EmailTemplateService>().SaveAsync(s.EmailTemplate, "Repayment notice", "Repayment starts soon, {FirstName}",
                "Dear {FirstName}, your loan {LoanNumber} (account {AccountNumber}, {RoleCode}) starts repayment. First payment {ScheduledPayment} due {NextPaymentDueDate}.", null); return 0; });
        var billTemplate = "BILL" + NewCode()[..8];
        if (billing)
            await fixture.AsUser(System, async (sp, _) => await sp.GetRequiredService<BillTemplateService>().UploadAsync(billTemplate, "Test bill", "bill.pdf", BillingTests.SampleTemplate()));
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender
            {
                LenderCode = s.LenderCode, LenderName = "Texas Scholarship Board", BorrowerCallCenterPhone = "+15125550100", Website = "https://www.example.org",
                AddressLine1 = "1200 Congress Ave", City = "Austin", StateProvince = "TX", PostalCode = "78701",
            };
            if (billing)
                (lender.BillTemplateCode, lender.PaymentAddressLine1, lender.PaymentCity, lender.PaymentStateProvince, lender.PaymentPostalCode, lender.BillReferenceCode) =
                    (billTemplate, "PO Box 12345", "Austin", "TX", "78711", "LOCKBOX 1");
            db.AddRange(lender,
                new DefermentType { DefermentTypeCode = s.TypeCode, Description = "In school", PendingTermsDaysBefore = 30 },
                new DefermentType { DefermentTypeCode = s.RestrictedCode, Description = "Forbearance", PendingTermsDaysBefore = 30, RequiresSpecialPermission = true });
            await db.SaveChangesAsync();
            db.Add(new LoanProgram
            {
                LoanTypeCode = s.ProgramCode, LoanProgramName = "Program", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 5m, OnTimePaymentPercent = 90m, DisclosureTemplateCode = disclosure,
                RepaymentNoticeEmailTemplateCode = s.EmailTemplate, LoadsIntoDefermentTypeCode = loadsDeferred ? s.TypeCode : null,
                AllowedDefermentTypes = [new() { DefermentTypeCode = s.TypeCode }, new() { DefermentTypeCode = s.RestrictedCode }],
                DelinquencySteps = [new LoanProgramDelinquencyStep { DaysLate = 30, ActionCode = DelinquencyActionCodes.LateFee }],
            });
            await db.SaveChangesAsync();
        });
        return s;
    }

    private async Task<(int LoanId, string Number)> LoadAsync(Setup s, DateOnly interestStart, DateOnly? repaymentStarts = null, string? email = "dana@example.test")
    {
        var sourceId = "DS-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Deferment service " + NewCode(), "DS"));
            return (await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "DS",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = s.LenderCode, LoanTypeCode = s.ProgramCode, LoanOpenDate = interestStart,
                        OriginalPrincipalAmount = 10000m, PrincipalBalance = 10000m, InterestStartDate = interestStart, RepaymentTriggerDate = repaymentStarts,
                        Borrower = new()
                        {
                            FirstName = "Dana", LastName = "Svc" + NewCode()[..5], DateOfBirth = new(1999, 4, 5), Ssn = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(),
                            Email = email, Addresses = [new() { Line1 = "3 Third St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId)).Results[0];
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        return (await fixture.AsUser(System, (_, db) => db.Loans.Where(l => l.SourceLoanId == sourceId).Select(l => l.LoanId).SingleAsync()), result.LoanNumber!);
    }

    /// <summary>A loan in repayment with two payments made (paid through 2026-11-15).</summary>
    private async Task<(int LoanId, string Number)> RepayingLoanAsync(Setup s)
    {
        var loan = await LoadAsync(s, new DateOnly(2026, 9, 15));
        foreach (var day in new[] { new DateOnly(2026, 10, 15), new DateOnly(2026, 11, 15) })
        {
            var row = await LoanAsync(loan.LoanId);
            var term = await fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().SingleAsync(t => t.LoanId == loan.LoanId));
            await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loan.LoanId, row.RowVersion, term.ExpectedPaymentAmount, day, PaymentSources.Check, null));
        }
        Assert.Equal(new DateOnly(2026, 12, 15), (await LoanAsync(loan.LoanId)).NextPaymentDueDate);
        return loan;
    }

    private Task<Loan> LoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    private Task<List<PaymentTerm>> TermsAsync(int loanId) =>
        fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loanId).OrderBy(t => t.PaymentTermId).ToListAsync());

    private Task<int> StaffAsync(bool restricted = true, bool canMove = true, bool canDeleteTerms = true, bool pastDue = true, bool backDate = true, bool waive = true) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"defer-{Guid.NewGuid():N}@example.test", DisplayName = "Deferment test" };
        user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanDeferment))!.Fields
            .Where(f => (restricted || f.Field != nameof(LoanDeferment.IsRestrictedType)) && (canMove || f.Field != nameof(LoanDeferment.ExpectedEndDate))
                && (pastDue || f.Field != nameof(LoanDeferment.IsGrantedWhilePastDue)) && (backDate || f.Field != nameof(LoanDeferment.IsBackDated)))
            .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        if (waive)
            user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanLateFeeWaiver))!.Fields.Where(f => f.Field is FieldCatalog.CreateField)
                .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        if (canDeleteTerms)
            user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(PaymentTerm))!.Fields.Where(f => f.Field is FieldCatalog.DeleteField)
                .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> As<T>(int user, Func<DefermentService, Task<T>> call) => fixture.AsUser(user, (sp, _) => call(sp.GetRequiredService<DefermentService>()));

    private Task<int> GrantAsync(int staff, int loanId, string type, DateOnly end, string? note = null) =>
        As(staff, d => d.GrantAsync(loanId, null, type, end, note));

    private Task<DefermentRunSummary> RunAsync(string number, DateOnly asOf, IEmailSender? sender = null) => fixture.AsUser(System, (sp, _) =>
        new DefermentRunner(sp.GetRequiredService<IDbContextFactory<SlsDbContext>>(), sp.GetRequiredService<BillingGroupAssigner>(), sender ?? new FakeEmailSender())
            .RunAsync(asOf, dryRun: false, [number]));

    [Fact]
    public async Task Deferring_a_loan_in_repayment_keeps_its_terms_as_history_and_resuming_counts_them_toward_the_maximum()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();

        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1), "Back in school");

        var loan = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Deferred, null, null, null), (loan.LoanStatus, loan.NextPaymentDueDate, loan.PaymentDueDay, loan.CurrentPaymentTermId));
        Assert.Equal(D(3, 2), loan.RepaymentTriggerDate);
        var kept = Assert.Single(await TermsAsync(loanId)); // history, cut back to the two payments already due
        Assert.Equal(2, kept.NumberOfPayments);
        var deferment = await fixture.AsUser(System, (_, db) => db.LoanDeferments.AsNoTracking().SingleAsync(d => d.LoanId == loanId));
        Assert.Equal((DefermentStatuses.Open, s.TypeCode, Today, D(3, 1), false, "Back in school"),
            (deferment.Status, deferment.DefermentTypeCode, deferment.StartDate, deferment.ExpectedEndDate, deferment.IsRestrictedType, deferment.Note));

        // Terms for when repayment resumes: the maximum less the two payments already made.
        var made = await RunAsync(number, D(2, 5));
        Assert.Equal(DefermentRunner.TermsMade, Assert.Single(made.Actions).Kind);
        var terms = await TermsAsync(loanId);
        Assert.Equal(2, terms.Count);
        Assert.Equal((118, D(4, 1), DisclosureStatuses.Pending), (terms[1].NumberOfPayments, terms[1].FirstPaymentDueDate, terms[1].DisclosureStatus));

        await RunAsync(number, D(3, 2));
        var resumed = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Active, (DateOnly?)D(4, 1), (int?)terms[1].PaymentTermId), (resumed.LoanStatus, resumed.NextPaymentDueDate, resumed.CurrentPaymentTermId));
        Assert.Equal(120, RepaymentSchedule.Build((await TermsAsync(loanId)).Select(t => new TermStep(t.PaymentTermId, t.PaymentTermId, t.ExpectedPaymentAmount, t.NumberOfPayments, t.FirstPaymentDueDate))).Payments.Count); // the lifetime maximum

        // After resuming, the schedule has a gap where the deferment was; checking the loan's terms isn't refused for it.
        var pending = (await TermsAsync(loanId))[1];
        var check = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<PaymentTermService>().CheckAsync(pending));
        Assert.Empty(check.Problems);
    }

    [Fact]
    public async Task A_restricted_type_needs_its_permission_and_is_recorded_as_restricted()
    {
        var s = await NewProgramAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var ordinary = await StaffAsync(restricted: false);
        var manager = await StaffAsync();

        await Assert.ThrowsAsync<FieldPermissionException>(() => GrantAsync(ordinary, loanId, s.RestrictedCode, D(3, 1)));
        Assert.Equal(LoanStatuses.Active, (await LoanAsync(loanId)).LoanStatus);
        await GrantAsync(ordinary, loanId, s.TypeCode, D(3, 1)); // the ordinary type is fine for them
        await fixture.AsUser(System, async db => { var d = await db.LoanDeferments.SingleAsync(x => x.LoanId == loanId); d.Status = DefermentStatuses.Ended; await db.SaveChangesAsync(); });
        await fixture.AsUser(System, async db => { var l = await db.Loans.SingleAsync(x => x.LoanId == loanId); l.LoanStatus = LoanStatuses.Active; l.NextPaymentDueDate = D(1, 15); await db.SaveChangesAsync(); });

        await GrantAsync(manager, loanId, s.RestrictedCode, D(4, 1));
        Assert.True((await fixture.AsUser(System, (_, db) => db.LoanDeferments.AsNoTracking().Where(d => d.LoanId == loanId && d.Status == DefermentStatuses.Open).SingleAsync())).IsRestrictedType);
    }

    [Fact]
    public async Task A_loan_is_only_deferred_when_it_can_be()
    {
        var s = await NewProgramAsync();
        var staff = await StaffAsync();
        var (loanId, _) = await RepayingLoanAsync(s);
        var viewer = await StaffAsync(restricted: false, canMove: false);

        await Assert.ThrowsAsync<ValidationException>(() => GrantAsync(staff, loanId, s.TypeCode, Today.AddDays(-1)));       // can't end before today
        await Assert.ThrowsAsync<ValidationException>(() => GrantAsync(staff, loanId, "NOSUCH", D(3, 1)));                    // unknown type
        await fixture.AsUser(System, async db => { (await db.Loans.SingleAsync(l => l.LoanId == loanId)).AmountPastDue = 5m; await db.SaveChangesAsync(); });
        var noPastDue = await StaffAsync(pastDue: false); // a loan that is behind needs its own permission (Q-135 b)
        await Assert.ThrowsAsync<FieldPermissionException>(() => GrantAsync(noPastDue, loanId, s.TypeCode, D(3, 1)));
        await fixture.AsUser(System, async db => { (await db.Loans.SingleAsync(l => l.LoanId == loanId)).AmountPastDue = 0m; await db.SaveChangesAsync(); });

        // Nothing has fallen due on a loan whose first payment is still ahead.
        var fresh = await LoadAsync(s, Today);
        var tooSoon = await Assert.ThrowsAsync<ValidationException>(() => GrantAsync(staff, fresh.LoanId, s.TypeCode, D(3, 1)));
        Assert.Contains("no payments due yet", tooSoon.Message);

        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));
        var again = await Assert.ThrowsAsync<ValidationException>(() => GrantAsync(staff, loanId, s.TypeCode, D(4, 1)));
        Assert.Contains("already deferred", again.Message);
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(System, async (_, db) =>
        {
            var noCreate = new AppUser { AdLogin = $"nocreate-{Guid.NewGuid():N}@example.test", DisplayName = "No create" };
            db.AppUsers.Add(noCreate);
            await db.SaveChangesAsync();
            return await fixture.AsUser(noCreate.UserId, (sp, _) => sp.GetRequiredService<DefermentService>().GrantAsync(loanId, null, s.TypeCode, D(3, 1), null));
        }));
        Assert.NotNull(viewer);
    }

    [Fact]
    public async Task Moving_a_deferments_end_removes_the_pending_terms_and_they_are_made_again_for_the_new_date()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();
        var noDelete = await StaffAsync(canDeleteTerms: false);
        var noMove = await StaffAsync(canMove: false);
        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));
        await RunAsync(number, D(2, 5)); // pending terms for repayment starting March 2
        Assert.Equal(2, (await TermsAsync(loanId)).Count);

        var line = (await As(staff, d => d.ListAsync(loanId))).Single();
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(noMove, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, D(4, 1), "Longer"); return 0; }));
        await Assert.ThrowsAsync<ValidationException>(() => As(staff, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, D(4, 1), " "); return 0; })); // a reason is required
        await Assert.ThrowsAsync<ValidationException>(() => As(staff, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, Today.AddDays(-30), "Too early"); return 0; })); // not before it started
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(noDelete, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, D(4, 1), "Longer"); return 0; })); // the pending terms need deleting

        await As(staff, async d => { await d.ChangeEndAsync(line.LoanDefermentId, line.RowVersion, D(4, 1), "Another term"); return 0; });
        Assert.Single(await TermsAsync(loanId)); // only the history is left
        var loan = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Deferred, (DateOnly?)D(4, 2)), (loan.LoanStatus, loan.RepaymentTriggerDate));
        var moved = (await As(staff, d => d.ListAsync(loanId))).Single();
        Assert.Equal(D(4, 1), moved.ExpectedEndDate);
        Assert.Contains("End moved from", moved.Note);

        await RunAsync(number, D(3, 10)); // 30 days before April 2 is March 3
        var terms = await TermsAsync(loanId);
        Assert.Equal((2, D(5, 2), DisclosureStatuses.Pending), (terms.Count, terms[1].FirstPaymentDueDate, terms[1].DisclosureStatus)); // April 2 + 30 days = May 2
    }

    [Fact]
    public async Task The_repayment_notice_email_goes_to_the_borrower_when_the_pending_terms_are_made()
    {
        var s = await NewProgramAsync(loadsDeferred: true, withEmail: true);
        var (loanId, number) = await LoadAsync(s, new DateOnly(2026, 11, 1), D(3, 2));
        var sender = new FakeEmailSender();

        Assert.Empty((await RunAsync(number, D(1, 15), sender)).Actions);
        Assert.Empty(sender.Sent);
        var run = await RunAsync(number, D(2, 5), sender);

        var message = Assert.Single(sender.Sent);
        Assert.Equal("dana@example.test", message.To);
        Assert.Contains(number, message.Body);
        Assert.Contains("04/01/2027", message.Body.Replace("2027-04-01", "04/01/2027")); // the first payment date
        Assert.Contains("; email sent", Assert.Single(run.Actions).Detail);
        Assert.Empty((await RunAsync(number, D(2, 6), sender)).Actions); // never twice
        Assert.Single(sender.Sent);
        Assert.Equal(DisclosureStatuses.Pending, Assert.Single(await TermsAsync(loanId)).DisclosureStatus);
    }

    [Fact]
    public async Task A_missing_address_or_a_failed_send_never_stops_the_terms_being_made()
    {
        var s = await NewProgramAsync(loadsDeferred: true, withEmail: true);
        var (noEmailLoan, noEmailNumber) = await LoadAsync(s, new DateOnly(2026, 11, 1), D(3, 2), email: null);
        var (failLoan, failNumber) = await LoadAsync(s, new DateOnly(2026, 11, 1), D(3, 2));

        var none = await RunAsync(noEmailNumber, D(2, 5), new FakeEmailSender());
        Assert.Contains("no email address", Assert.Single(none.Actions).Detail);
        var failed = await RunAsync(failNumber, D(2, 5), new FakeEmailSender { Fail = true });
        Assert.Contains("couldn't be sent", Assert.Single(failed.Actions).Detail);
        Assert.Single(await TermsAsync(noEmailLoan));
        Assert.Single(await TermsAsync(failLoan));
    }

    [Fact]
    public async Task Undoing_a_deferment_puts_the_loan_back_exactly_as_it_was_and_removes_pending_terms()
    {
        var s = await NewProgramAsync();
        var (loanId, number) = await RepayingLoanAsync(s);
        var staff = await StaffAsync();
        var noDelete = await StaffAsync(canDeleteTerms: false);
        var before = await LoanAsync(loanId);
        var original = Assert.Single(await TermsAsync(loanId));

        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));
        await RunAsync(number, D(2, 5)); // pending terms made
        Assert.Equal(2, (await TermsAsync(loanId)).Count);
        var line = (await As(staff, d => d.ListAsync(loanId))).Single();
        Assert.True(line.CanUndo);

        await Assert.ThrowsAsync<ValidationException>(() => As(staff, async d => { await d.CancelAsync(line.LoanDefermentId, line.RowVersion, " "); return 0; })); // a reason is required
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(noDelete, async d => { await d.CancelAsync(line.LoanDefermentId, line.RowVersion, "Entered on the wrong loan"); return 0; }));

        await As(staff, async d => { await d.CancelAsync(line.LoanDefermentId, line.RowVersion, "Entered on the wrong loan"); return 0; });
        var after = await LoanAsync(loanId);
        Assert.Equal((LoanStatuses.Active, before.NextPaymentDueDate, before.PaymentDueDay, before.CurrentPaymentTermId, before.PartialPaymentAmount, null),
            (after.LoanStatus, after.NextPaymentDueDate, after.PaymentDueDay, after.CurrentPaymentTermId, after.PartialPaymentAmount, after.RepaymentTriggerDate));
        var terms = await TermsAsync(loanId);
        Assert.Equal(original.NumberOfPayments, Assert.Single(terms).NumberOfPayments); // the payment count is back, the pending terms are gone
        var undone = (await As(staff, d => d.ListAsync(loanId))).Single();
        Assert.Equal(DefermentStatuses.Cancelled, undone.Status);
        Assert.Contains("Entered on the wrong loan", undone.Note);
        Assert.False(undone.CanUndo);
        Assert.Empty((await RunAsync(number, D(3, 2))).Actions); // the run leaves it alone

        // And it can be deferred again afterwards.
        await GrantAsync(staff, loanId, s.TypeCode, D(4, 1));
        Assert.Equal(LoanStatuses.Deferred, (await LoanAsync(loanId)).LoanStatus);
    }

    [Fact]
    public async Task A_deferment_can_only_be_undone_when_there_is_something_to_go_back_to()
    {
        var s = await NewProgramAsync();
        var staff = await StaffAsync();
        var noStatus = await fixture.AsUser(System, async (_, db) =>
        {
            var user = new AppUser { AdLogin = $"nostatus-{Guid.NewGuid():N}@example.test", DisplayName = "No status" };
            user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanDeferment))!.Fields
                .Where(f => f.Field != nameof(LoanDeferment.Status)).Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
            return user.UserId;
        });
        Task Undo(int user, DefermentLine l) => As(user, async d => { await d.CancelAsync(l.LoanDefermentId, l.RowVersion, "Oops"); return 0; });

        // A loan loaded deferred was never in repayment.
        var deferredProgram = await NewProgramAsync(loadsDeferred: true);
        var (loadedId, _) = await LoadAsync(deferredProgram, new DateOnly(2026, 11, 1), D(3, 2));
        var loaded = (await As(staff, d => d.ListAsync(loadedId))).Single();
        Assert.False(loaded.CanUndo);
        var nothing = await Assert.ThrowsAsync<ValidationException>(() => Undo(staff, loaded));
        Assert.Contains("loaded deferred", nothing.Message);

        // The due date it would go back to has passed.
        var (loanId, _) = await RepayingLoanAsync(s);
        await GrantAsync(staff, loanId, s.TypeCode, D(3, 1));
        var line = (await As(staff, d => d.ListAsync(loanId))).Single();
        await Assert.ThrowsAsync<FieldPermissionException>(() => Undo(noStatus, line));
        await fixture.AsUser(System, async db => { (await db.LoanDeferments.SingleAsync(d => d.LoanId == loanId)).PriorNextPaymentDueDate = Today.AddDays(-1); await db.SaveChangesAsync(); });
        var latest = (await As(staff, d => d.ListAsync(loanId))).Single();
        var late = await Assert.ThrowsAsync<ValidationException>(() => Undo(staff, latest));
        Assert.Contains("has passed", late.Message);
    }
}
