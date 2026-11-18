using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Sls.Application;
using Sls.Application.Billing;
using Sls.Application.Mail;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

/// <summary>The late schedule's emails and letters, run by the nightly delinquency job (docs/02-data-model.md, Q-86, Q-87, Q-149).</summary>
[Collection(DatabaseCollection.Name)]
public class LateScheduleTests(DatabaseFixture fixture) : IDisposable
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private readonly string _printFolder = Directory.CreateTempSubdirectory("sls-late-").FullName;

    public void Dispose() => Directory.Delete(_printFolder, recursive: true);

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

    /// <summary>A PDF with one text box for each name, as staff make with a PDF editor.</summary>
    private static byte[] FormPdf(params string[] names)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        var annotations = new PdfArray(doc);
        for (var i = 0; i < names.Length; i++)
        {
            var widget = new PdfDictionary(doc);
            widget.Elements.SetName("/Subtype", "/Widget");
            widget.Elements.SetName("/FT", "/Tx");
            widget.Elements.SetString("/T", names[i]);
            widget.Elements.SetRectangle("/Rect", new PdfRectangle(new XPoint(72, 700 - i * 20), new XPoint(300, 714 - i * 20)));
            doc.Internals.AddObject(widget);
            annotations.Elements.Add(widget.Reference!);
        }
        page.Elements.Add("/Annots", annotations);
        using var stream = new MemoryStream();
        doc.Save(stream);
        return stream.ToArray();
    }

    private sealed record Setup(int LoanId, string LoanNumber, string BorrowerAccount, string CosignerAccount);

    /// <summary>
    /// A $100-a-month loan next due 2026-04-01 whose program has an email at 10 days late, a call at 15 and a letter at 20, with no late fee.
    /// The borrower has an email and an address; the cosigner has an email and no address.
    /// </summary>
    private Task<Setup> NewLoanAsync(bool borrowerEmail = true, bool cosignerEmail = true, bool borrowerAddress = true, string returnedMail = ReturnedMailCodes.None, bool identityTheft = false) =>
        fixture.AsUser(System, async (_, db) =>
        {
            var code = NewCode();
            var lender = new Lender { LenderCode = code, LenderName = "Late test " + code, BorrowerCallCenterPhone = "800-555-0100" };
            var program = new LoanProgram
            {
                LoanTypeCode = code, LoanProgramName = "Late test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 5m, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            var emailTemplate = new CorrespondenceTemplate
            {
                TemplateCode = "E" + code[..8], Channel = CorrespondenceChannels.Email, Version = 1,
                Subject = "Loan {LoanNumber} is late",
                Body = "Dear {FirstName}, account {AccountNumber}-{RoleCode}, loan {LoanNumber}: {AmountPastDue} is past due, {DaysPastDue} days. Call {BorrowerCallCenterPhone}.",
            };
            var letterTemplate = new CorrespondenceTemplate
            {
                TemplateCode = "L" + code[..8], Channel = CorrespondenceChannels.LateLetter, Version = 1, PdfFileName = "late.pdf",
                PdfTemplate = FormPdf("AccountNumber", "LoanNumber", "RoleCode", "FirstName", "AmountPastDue"),
            };
            program.DelinquencySteps.AddRange(
            [
                new LoanProgramDelinquencyStep { DaysLate = 10, ActionCode = DelinquencyActionCodes.Email, TemplateCode = emailTemplate.TemplateCode },
                new LoanProgramDelinquencyStep { DaysLate = 15, ActionCode = DelinquencyActionCodes.Call },
                new LoanProgramDelinquencyStep { DaysLate = 20, ActionCode = DelinquencyActionCodes.Letter, TemplateCode = letterTemplate.TemplateCode },
            ]);
            Person NewPerson(string first, bool hasEmail, bool hasAddress) => new()
            {
                AccountNumber = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(), FirstName = first, LastName = "Late" + code[..5],
                Email = hasEmail ? $"{first.ToLowerInvariant()}@example.test" : null,
                IdentityTheftStatus = identityTheft && first == "Bo" ? IdentityTheftStatuses.Claimed : IdentityTheftStatuses.None,
                Addresses = hasAddress
                    ? [new PersonAddress { AddressLine1 = "1 Main St", City = "Lincoln", StateProvince = "NE", PostalCode = "68508", IsPrimary = true, ReturnedMailCode = returnedMail }]
                    : [],
            };
            var borrower = NewPerson("Bo", borrowerEmail, borrowerAddress);
            var cosigner = NewPerson("Cy", cosignerEmail, hasAddress: false);
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(1_000_000, 8_999_999)), SourceLoanId = "LATE-" + code, Lender = lender, Program = program,
                LoanStatus = LoanStatuses.Active, LoanStatusDate = D(1, 1), LoanOpenDate = D(1, 1), OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m,
                InterestStartDate = D(1, 1), RateType = RateTypes.Fixed, CurrentInterestRate = 5m, NextPaymentDueDate = D(4, 1), PaymentDueDay = 1,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(1, 1), FirstPaymentDueDate = D(4, 1) };
            db.AddRange(lender, program, emailTemplate, letterTemplate, borrower, cosigner, loan, term,
                new LoanParty { Loan = loan, Person = borrower, Role = PartyRoles.Borrower, IdentityTheftAffected = identityTheft },
                new LoanParty { Loan = loan, Person = cosigner, Role = PartyRoles.Cosigner, Sequence = 1 });
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return new Setup(loan.LoanId, loan.LoanNumber, borrower.AccountNumber, cosigner.AccountNumber);
        });

    private Task<DelinquencySummary> RunAsync(FakeEmailSender sender, Setup setup, DateOnly asOf, bool dryRun = false) =>
        fixture.AsUser(System, (sp, _) =>
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Sls.Application.Letters.DisclosureService.PrintFolderSetting] = _printFolder }).Build();
            var service = new DelinquencyService(sp.GetRequiredService<IDbContextFactory<SlsDbContext>>(), sender, new FolderPrintFileStore(), config, TimeProvider.System);
            return service.RunAsync(asOf, dryRun, [setup.LoanNumber]);
        });

    private Task<List<LoanDelinquencyAction>> ActionsAsync(int loanId) => fixture.AsUser(System, (_, db) =>
        db.LoanDelinquencyActions.AsNoTracking().Where(a => a.LoanId == loanId).OrderBy(a => a.DaysLateWhenTriggered).ThenBy(a => a.LoanDelinquencyActionId).ToListAsync());

    private Task SetNextDueAsync(int loanId, DateOnly due) => fixture.AsUser(System, async (_, db) =>
    {
        (await db.Loans.SingleAsync(l => l.LoanId == loanId)).NextPaymentDueDate = due;
        await db.SaveChangesAsync();
        return 0;
    });

    [Fact]
    public async Task Each_step_fires_once_when_reached_and_goes_to_the_borrower_and_the_cosigner()
    {
        var setup = await NewLoanAsync();
        var sender = new FakeEmailSender();

        // 20 days late: the email (10), the call (15) and the letter (20) are all reached.
        var summary = await RunAsync(sender, setup, D(4, 21));
        Assert.Equal(2, sender.Sent.Count); // borrower and cosigner
        Assert.Equal(["bo@example.test", "cy@example.test"], sender.Sent.Select(m => m.To));
        Assert.Equal($"Loan {setup.LoanNumber} is late", sender.Sent[0].Subject);
        Assert.Contains($"account {setup.BorrowerAccount}-B, loan {setup.LoanNumber}: $100.00 is past due, 20 days. Call 800-555-0100.", sender.Sent[0].Body);
        Assert.Contains($"account {setup.CosignerAccount}-C", sender.Sent[1].Body); // the cosigner's own account number and role code

        var actions = await ActionsAsync(setup.LoanId);
        Assert.Equal([DelinquencyActionCodes.Email, DelinquencyActionCodes.Call, DelinquencyActionCodes.Letter], actions.Select(a => a.ActionCode));
        Assert.Equal([DelinquencyActionStatuses.Done, DelinquencyActionStatuses.Pending, DelinquencyActionStatuses.Done], actions.Select(a => a.Status));

        // The letter was made for the borrower; the cosigner has no address, so that one is skipped with the reason and no email stands in.
        var letters = await fixture.AsUser(System, (_, db) => db.GeneratedLetters.AsNoTracking().Where(l => l.LoanId == setup.LoanId).ToListAsync());
        var letter = Assert.Single(letters);
        Assert.Equal(PrintStatuses.Ready, letter.PrintStatus);
        Assert.Equal(1, BillPdf.PageCount(letter.PdfContent));
        Assert.Empty(BillPdf.FieldNames(letter.PdfContent)); // flattened
        Assert.Single(Directory.GetFiles(_printFolder, "*_LATE_*.pdf"));
        var skipped = summary.Notices.Single(n => n.Channel == CorrespondenceChannels.LateLetter && n.Status == DeliveryStatuses.Skipped);
        Assert.Equal((PartyRoles.Cosigner, "No mailing address on file"), (skipped.RoleCode, skipped.Detail));

        // Running again, even a day later, makes nothing new.
        var again = await RunAsync(sender, setup, D(4, 22));
        Assert.Empty(again.Notices);
        Assert.Equal(2, sender.Sent.Count);
        Assert.Equal(3, (await ActionsAsync(setup.LoanId)).Count);
    }

    [Fact]
    public async Task A_step_fires_again_after_the_loan_falls_back_below_it_and_then_reaches_it_again()
    {
        var setup = await NewLoanAsync();
        var sender = new FakeEmailSender();
        await RunAsync(sender, setup, D(4, 12)); // 11 days late: the email only
        Assert.Single(await ActionsAsync(setup.LoanId));
        Assert.Equal(2, sender.Sent.Count);

        await SetNextDueAsync(setup.LoanId, D(4, 8)); // a payment moves the due date: 4 days late, below the email's 10
        await RunAsync(sender, setup, D(4, 12));
        var rearmed = Assert.Single(await ActionsAsync(setup.LoanId));
        Assert.False(rearmed.CountsAsFired);

        await SetNextDueAsync(setup.LoanId, D(4, 1)); // behind again
        await RunAsync(sender, setup, D(4, 13));
        var actions = await ActionsAsync(setup.LoanId);
        Assert.Equal([false, true], actions.Select(a => a.CountsAsFired));
        Assert.Equal(4, sender.Sent.Count); // the email went out a second time
    }

    [Fact]
    public async Task A_failed_send_is_tried_once_more_the_next_night_and_then_left_failed()
    {
        var setup = await NewLoanAsync(cosignerEmail: false);
        var sender = new FakeEmailSender { Fail = true };
        await RunAsync(sender, setup, D(4, 12));
        var first = Assert.Single(await ActionsAsync(setup.LoanId));
        Assert.Equal((DelinquencyActionStatuses.Failed, (byte)1), (first.Status, first.AttemptCount));

        await RunAsync(sender, setup, D(4, 13)); // the retry fails too
        var second = Assert.Single(await ActionsAsync(setup.LoanId));
        Assert.Equal((DelinquencyActionStatuses.Failed, (byte)2), (second.Status, second.AttemptCount));
        sender.Fail = false;
        Assert.Empty((await RunAsync(sender, setup, D(4, 14))).Notices); // no third try
        Assert.Empty(sender.Sent);

        // A different loan whose retry works is done, and the borrower is emailed only once.
        var other = await NewLoanAsync(cosignerEmail: false);
        var flaky = new FakeEmailSender { Fail = true };
        await RunAsync(flaky, other, D(4, 12));
        flaky.Fail = false;
        await RunAsync(flaky, other, D(4, 13));
        var done = Assert.Single(await ActionsAsync(other.LoanId));
        Assert.Equal((DelinquencyActionStatuses.Done, (byte)2), (done.Status, done.AttemptCount));
        Assert.Single(flaky.Sent);
    }

    [Fact]
    public async Task When_nobody_can_be_reached_the_action_fails_with_the_reasons_and_is_not_retried()
    {
        var setup = await NewLoanAsync(borrowerEmail: false, cosignerEmail: false);
        var sender = new FakeEmailSender();
        await RunAsync(sender, setup, D(4, 12));
        var action = Assert.Single(await ActionsAsync(setup.LoanId));
        Assert.Equal((DelinquencyActionStatuses.Failed, (byte)2), (action.Status, action.AttemptCount));
        Assert.Contains("No email address on file", action.Notes);
        Assert.Empty(sender.Sent);
        Assert.Empty((await RunAsync(sender, setup, D(4, 13))).Notices);
    }

    [Fact]
    public async Task A_returned_mail_address_skips_the_letter_and_a_dry_run_sends_and_saves_nothing()
    {
        var setup = await NewLoanAsync(returnedMail: ReturnedMailCodes.Returned);
        var sender = new FakeEmailSender();
        var dry = await RunAsync(sender, setup, D(4, 21), dryRun: true);
        Assert.Empty(sender.Sent);
        Assert.Empty(await ActionsAsync(setup.LoanId));
        Assert.Equal(4, dry.Notices.Count); // two emails, and a letter for each person (both skipped: returned mail, no address)

        var real = await RunAsync(sender, setup, D(4, 21));
        var borrowerLetter = real.Notices.Single(n => n.Channel == CorrespondenceChannels.LateLetter && n.RoleCode == PartyRoles.Borrower);
        Assert.Equal((DeliveryStatuses.Skipped, "The address is marked returned mail"), (borrowerLetter.Status, borrowerLetter.Detail));
        var letter = (await ActionsAsync(setup.LoanId)).Single(a => a.ActionCode == DelinquencyActionCodes.Letter);
        Assert.Equal(DelinquencyActionStatuses.Failed, letter.Status); // nobody could be mailed
        Assert.Empty(Directory.GetFiles(_printFolder));
    }

    [Fact]
    public async Task Nothing_is_sent_during_an_identity_theft_claim()
    {
        var setup = await NewLoanAsync(identityTheft: true);
        var sender = new FakeEmailSender();
        var summary = await RunAsync(sender, setup, D(4, 21));
        Assert.Empty(summary.Notices);
        Assert.Empty(sender.Sent);
        Assert.Empty(await ActionsAsync(setup.LoanId));
    }

    // ---- The call queue (docs/02-data-model.md, "Call queue"; Q-87, Q-150) ----

    private Task<int> AddStaffAsync(bool canRecord = true, bool canView = true) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"call-{Guid.NewGuid():N}@example.test", DisplayName = "Call test" };
        if (canView)
            user.FieldPermissions.AddRange(FieldCatalog.Find(nameof(LoanDelinquencyAction))!.Fields
                .Where(f => canRecord || f.Field is not (nameof(LoanDelinquencyAction.Status) or nameof(LoanDelinquencyAction.Outcome)))
                .Select(f => new UserFieldPermission { EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> AsStaff<T>(int userId, Func<DelinquencyActionService, Task<T>> action) =>
        fixture.AsUser(userId, (sp, _) => action(sp.GetRequiredService<DelinquencyActionService>()));

    private Task RecordAsync(int staff, CallQueueItem call, string outcome, string? notes = null) =>
        AsStaff(staff, async s => { await s.RecordCallAsync(call.ActionId, call.RowVersion, outcome, notes); return 0; });

    private async Task<CallQueueItem> WaitingCallAsync(Setup setup, int staff)
    {
        await RunAsync(new FakeEmailSender(), setup, D(4, 17)); // 16 days late: the email (10) goes, the call (15) waits for staff
        return Assert.Single(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber)));
    }

    [Fact]
    public async Task A_waiting_call_shows_the_phone_numbers_and_finishing_it_takes_it_off_the_queue()
    {
        var setup = await NewLoanAsync();
        await fixture.AsUser(System, async (_, db) =>
        {
            var borrower = await db.People.SingleAsync(p => p.AccountNumber == setup.BorrowerAccount);
            borrower.Phones.AddRange([new PersonPhone { PhoneNumber = "+14025550111", PhoneType = PhoneTypes.Home }, new PersonPhone { PhoneNumber = "+14025550122", PhoneType = PhoneTypes.Mobile, IsPrimary = true }]);
            await db.SaveChangesAsync();
            return 0;
        });
        var staff = await AddStaffAsync();
        var call = await WaitingCallAsync(setup, staff);

        Assert.Equal((setup.LoanNumber, 16, 15, 0), (call.LoanNumber, call.DaysPastDue, call.StepDaysLate, call.AttemptCount));
        Assert.StartsWith("Bo Late", call.BorrowerName);
        Assert.Equal(["+14025550122", "+14025550111"], call.Phones.Select(p => p.Number)); // the main number first

        await RecordAsync(staff, call, "CONTACTED", "Will pay Friday");
        Assert.Empty(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber)));
        var done = (await ActionsAsync(setup.LoanId)).Single(a => a.ActionCode == DelinquencyActionCodes.Call);
        Assert.Equal((DelinquencyActionStatuses.Done, (byte)1, "CONTACTED", (int?)staff, "Will pay Friday"), (done.Status, done.AttemptCount, done.Outcome, done.CompletedByUserId, done.Notes));
        var again = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => RecordAsync(staff, call, "LEFT_MSG"));
        Assert.Contains("already been recorded", again.Message);
    }

    [Fact]
    public async Task A_call_nobody_answers_comes_back_once_the_next_night_and_a_bad_number_does_not()
    {
        var setup = await NewLoanAsync();
        var staff = await AddStaffAsync();
        var sender = new FakeEmailSender();
        var call = await WaitingCallAsync(setup, staff);

        await RecordAsync(staff, call, "NO_ANSWER");
        var first = (await ActionsAsync(setup.LoanId)).Single(a => a.ActionCode == DelinquencyActionCodes.Call);
        Assert.Equal((DelinquencyActionStatuses.Failed, (byte)1), (first.Status, first.AttemptCount));
        Assert.Empty(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber))); // not until the night's run

        await RunAsync(sender, setup, D(4, 18));
        var back = Assert.Single(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber)));
        Assert.Equal(1, back.AttemptCount);

        await RecordAsync(staff, back, "NO_ANSWER", "Voicemail full");
        await RunAsync(sender, setup, D(4, 19));
        Assert.Empty(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber))); // the one retry is used
        var second = (await ActionsAsync(setup.LoanId)).Single(a => a.ActionCode == DelinquencyActionCodes.Call);
        Assert.Equal((DelinquencyActionStatuses.Failed, (byte)2, "Voicemail full"), (second.Status, second.AttemptCount, second.Notes));

        // A bad number is never put back.
        var other = await NewLoanAsync();
        var waiting = await WaitingCallAsync(other, staff);
        await RecordAsync(staff, waiting, "BAD_NUMBER");
        await RunAsync(sender, other, D(4, 18));
        Assert.Empty(await AsStaff(staff, s => s.QueueAsync(other.LoanNumber)));
        Assert.Equal((byte)2, (await ActionsAsync(other.LoanId)).Single(a => a.ActionCode == DelinquencyActionCodes.Call).AttemptCount);
    }

    [Fact]
    public async Task Only_staff_allowed_to_may_record_a_call_and_an_identity_theft_claim_takes_it_off_the_queue()
    {
        var staff = await AddStaffAsync();
        var viewer = await AddStaffAsync(canRecord: false);
        var nobody = await AddStaffAsync(canView: false);
        var setup = await NewLoanAsync();
        var call = await WaitingCallAsync(setup, staff);

        Assert.Single(await AsStaff(viewer, s => s.QueueAsync(setup.LoanNumber))); // can see it
        await Assert.ThrowsAsync<FieldPermissionException>(() => RecordAsync(viewer, call, "CONTACTED"));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsStaff(nobody, s => s.QueueAsync(setup.LoanNumber)));
        var bad = await Assert.ThrowsAsync<Sls.Application.Editing.ValidationException>(() => RecordAsync(staff, call, "SHRUGGED"));
        Assert.Contains("Choose what happened", bad.Message);

        // The Delinquency Actions list and the loan's own list show every action.
        var rows = await AsStaff(viewer, s => s.ForLoanAsync(setup.LoanId));
        Assert.Contains(rows, r => r.ActionCode == DelinquencyActionCodes.Call && r.Status == DelinquencyActionStatuses.Pending);
        Assert.Contains(rows, r => r.ActionCode == DelinquencyActionCodes.Email && r.Status == DelinquencyActionStatuses.Done);
        Assert.Single(await AsStaff(viewer, s => s.SearchAsync(setup.LoanNumber, DelinquencyActionCodes.Email, DelinquencyActionStatuses.Done, null, null)));

        // A claim that opens after the call was queued takes it off the list.
        await fixture.AsUser(System, async (_, db) =>
        {
            var borrower = await db.People.SingleAsync(p => p.AccountNumber == setup.BorrowerAccount);
            borrower.IdentityTheftStatus = IdentityTheftStatuses.Claimed;
            (await db.LoanParties.SingleAsync(p => p.LoanId == setup.LoanId && p.PersonId == borrower.PersonId)).IdentityTheftAffected = true;
            await db.SaveChangesAsync();
            return 0;
        });
        Assert.Empty(await AsStaff(staff, s => s.QueueAsync(setup.LoanNumber)));
    }
}
