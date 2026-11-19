using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.LoanLoad;
using Sls.Application.Reporting;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>
/// The daily user activity reports and the delinquent loans report (docs/09-reports.md). Each test makes its own users, so it
/// only looks at what they did: the database is shared with the other tests, which change things on the same day.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class UserActivityReportTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private Task<int> AddUserAsync(string name, bool admin = false, params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"act-{Guid.NewGuid():N}@example.test", DisplayName = name, IsAdmin = admin };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private static string NewName(string prefix) => $"{prefix} {NewCode()}";

    private sealed record Borrower(int LoanId, int PersonId, int LenderId, string LoanNumber, string AccountNumber, string Name, string LenderCode, string TypeCode);

    /// <summary>A loan with its borrower, as the loan load would leave it ($10,000 at 3.65%, $100 a month).</summary>
    private Task<Borrower> NewBorrowerLoanAsync(int? lenderId = null, string? typeCode = null, int daysPastDue = 0, decimal amountPastDue = 0m) =>
        fixture.AsUser(System, async (_, db) =>
        {
            var code = NewCode();
            var lender = lenderId is { } id ? await db.Lenders.SingleAsync(l => l.LenderId == id) : new Lender { LenderCode = code, LenderName = "Activity test " + code };
            var program = typeCode is null
                ? new LoanProgram
                {
                    LoanTypeCode = code, LoanProgramName = "Activity test", Lender = lender, MinimumPaymentAmount = 50m, MaximumRepaymentTermMonths = 120,
                    RateType = RateTypes.Fixed, FixedInterestRate = 3.65m, DaysToFirstPayment = 31, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
                }
                : await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == typeCode);
            var person = new Person
            {
                AccountNumber = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(), FirstName = "Ann", LastName = "Act" + code[..5], Email = "old@example.test",
            };
            var loan = new Loan
            {
                LoanNumber = LoanNumbers.FromCounter(Random.Shared.Next(1_000_000, 4_999_999)), SourceLoanId = "ACT-" + code,
                Lender = lender, Program = program, LoanStatus = LoanStatuses.Active, LoanStatusDate = D(6, 15), LoanOpenDate = D(6, 15),
                OriginalPrincipalAmount = 10_000m, PrincipalBalance = 10_000m, InterestStartDate = D(7, 1), RateType = RateTypes.Fixed,
                CurrentInterestRate = 3.65m, NextPaymentDueDate = D(8, 1), PaymentDueDay = 1, DaysPastDue = daysPastDue, AmountPastDue = amountPastDue,
            };
            var term = new PaymentTerm { Loan = loan, ExpectedPaymentAmount = 100m, NumberOfPayments = 120, EffectiveDate = D(7, 1), FirstPaymentDueDate = D(8, 1) };
            if (lenderId is null) db.Add(lender);
            if (typeCode is null) db.Add(program);
            db.AddRange(person, loan, term, new LoanParty { Loan = loan, Person = person, Role = PartyRoles.Borrower });
            db.LoanTransactions.Add(new LoanTransaction { Loan = loan, TransactionType = TransactionTypes.Load, PrincipalChange = 10_000m, EffectiveDate = D(6, 15) });
            await db.SaveChangesAsync();
            loan.CurrentPaymentTermId = term.PaymentTermId;
            await db.SaveChangesAsync();
            return new Borrower(loan.LoanId, person.PersonId, lender.LenderId, loan.LoanNumber, person.AccountNumber, $"{person.FirstName} {person.LastName}", lender.LenderCode, program.LoanTypeCode);
        });

    /// <summary>The business day that includes now: the one after the last that ended.</summary>
    private Task<DateOnly> TodayAsync() =>
        fixture.AsUser(System, async (sp, _) => (await sp.GetRequiredService<UserActivityReportService>().LatestDayAsync()).AddDays(1));

    private async Task<UserActivityReport> ReportAsync(int viewer, ActivityReportKind kind, ActivitySort sort = ActivitySort.User)
    {
        var today = await TodayAsync();
        return await fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<UserActivityReportService>().GetAsync(kind, today, sort));
    }

    private Task<bool> CanViewAsync(int viewer, ActivityReportKind kind) =>
        fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<UserActivityReportService>().CanViewAsync(kind));

    private async Task PostAsync(int userId, int loanId, decimal amount)
    {
        var loan = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));
        await fixture.AsUser(userId, (sp, _) => sp.GetRequiredService<PaymentService>().PostAsync(loanId, loan.RowVersion, amount, D(10, 15), PaymentSources.Check));
    }

    [Fact]
    public async Task Financial_lists_what_people_did_to_the_balances_and_leaves_out_the_system()
    {
        var b = await NewBorrowerLoanAsync();
        var posterName = NewName("Poster");
        var poster = await AddUserAsync(posterName, false, (nameof(Payment), FieldCatalog.CreateField, AccessLevels.Update));
        var viewer = await AddUserAsync(NewName("Viewer"), false, (nameof(Payment), nameof(Payment.PaymentSource), AccessLevels.Inquiry));
        var nobody = await AddUserAsync(NewName("Nobody"), false, (nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry));

        await PostAsync(poster, b.LoanId, 100m);
        await PostAsync(System, b.LoanId, 50m); // the SYSTEM user: jobs and loads, not a person

        var report = await ReportAsync(viewer, ActivityReportKind.Financial);
        var mine = report.Money.Where(m => m.LoanId == b.LoanId).ToList();
        Assert.NotEmpty(mine);
        Assert.All(mine, m => Assert.Equal((posterName, b.AccountNumber, b.Name), (m.UserName, m.AccountNumber, m.BorrowerName)));
        var payment = Assert.Single(mine, m => m.TransactionType == TransactionTypes.Payment);
        Assert.Equal(-100m, payment.Principal + payment.Interest + payment.LateFees); // it reduces what is owed
        Assert.Equal(PaymentSources.Check, payment.Source);
        Assert.Equal(D(10, 15), payment.EffectiveDate);
        var line = Assert.Single(report.Users, u => u.UserName == posterName);
        Assert.Equal((mine.Count, 1), (line.Changes, line.Borrowers));
        Assert.DoesNotContain(report.Money, m => m.UserId == System);

        // By borrower, the same rows come out in account order.
        var byBorrower = await ReportAsync(viewer, ActivityReportKind.Financial, ActivitySort.Borrower);
        Assert.Equal(byBorrower.Money.Select(m => m.AccountNumber).OrderBy(a => a, StringComparer.Ordinal), byBorrower.Money.Select(m => m.AccountNumber));

        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(UserActivityPdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        var csv = global::System.Text.Encoding.UTF8.GetString(UserActivityReportService.Csv(report));
        Assert.Contains(b.LoanNumber, csv);
        Assert.Contains("Principal change", csv);

        Assert.False(await CanViewAsync(nobody, ActivityReportKind.Financial));
        var today = await TodayAsync();
        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            fixture.AsUser(nobody, (sp, _) => sp.GetRequiredService<UserActivityReportService>().GetAsync(ActivityReportKind.Financial, today, ActivitySort.User)));
    }

    [Fact]
    public async Task Demographic_shows_old_and_new_values_but_not_notes_or_the_systems_changes()
    {
        var b = await NewBorrowerLoanAsync();
        var other = await NewBorrowerLoanAsync();
        var editorName = NewName("Editor");
        var editor = await AddUserAsync(editorName, false,
            (nameof(Person), nameof(Person.Email), AccessLevels.Update), (nameof(PersonNote), FieldCatalog.CreateField, AccessLevels.Update));
        var viewer = await AddUserAsync(NewName("Viewer"), false, (nameof(Person), nameof(Person.FirstName), AccessLevels.Inquiry));

        await fixture.AsUser(editor, async db =>
        {
            (await db.People.SingleAsync(p => p.PersonId == b.PersonId)).Email = "new@example.test";
            db.PersonNotes.Add(new PersonNote { PersonId = b.PersonId, NoteText = "Called, left a message" });
            await db.SaveChangesAsync();
        });
        await fixture.AsUser(System, async db =>
        {
            (await db.People.SingleAsync(p => p.PersonId == other.PersonId)).Email = "system@example.test";
            await db.SaveChangesAsync();
        });

        var report = await ReportAsync(viewer, ActivityReportKind.Demographic);
        var change = Assert.Single(report.Changes, c => c.UserName == editorName);
        Assert.Equal((b.AccountNumber, b.Name, AuditActions.Update, "Person"), (change.AccountNumber, change.BorrowerName, change.Action, change.Kind));
        var field = Assert.Single(change.Fields);
        Assert.Equal(("Email", "old@example.test", "new@example.test"), (field.Field, field.OldValue, field.NewValue));
        Assert.DoesNotContain(report.Changes, c => c.Kind.Contains("Note", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(report.Changes, c => c.AccountNumber == other.AccountNumber);
        Assert.Contains("old@example.test", global::System.Text.Encoding.UTF8.GetString(UserActivityReportService.Csv(report)));
        Assert.Contains("old@example.test → new@example.test", UserActivityPdf.WhatChanged(change));
    }

    [Fact]
    public async Task Other_shows_payment_term_changes_but_leaves_balances_to_the_financial_report()
    {
        var b = await NewBorrowerLoanAsync();
        var userName = NewName("Servicer");
        var servicer = await AddUserAsync(userName, false,
            (nameof(PaymentTerm), nameof(PaymentTerm.ExpectedPaymentAmount), AccessLevels.Update), (nameof(Payment), FieldCatalog.CreateField, AccessLevels.Update));
        var viewer = await AddUserAsync(NewName("Viewer"), false, (nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry));

        await PostAsync(servicer, b.LoanId, 100m); // moves the principal balance and due date
        await fixture.AsUser(servicer, async db =>
        {
            (await db.PaymentTerms.SingleAsync(t => t.LoanId == b.LoanId)).ExpectedPaymentAmount = 125m;
            await db.SaveChangesAsync();
        });

        var report = await ReportAsync(viewer, ActivityReportKind.Other);
        var mine = report.Changes.Where(c => c.UserName == userName).ToList();
        var term = Assert.Single(mine); // only the term: the payment's effect on the loan is on the financial report
        Assert.Equal(("Payment Term", b.LoanNumber, b.AccountNumber), (term.Kind, term.LoanNumber, term.AccountNumber));
        var field = Assert.Single(term.Fields);
        Assert.Equal(("Expected Payment Amount", "100.00", "125.00"), (field.Field, field.OldValue, field.NewValue));
    }

    [Fact]
    public async Task Control_shows_only_the_setup_records_the_viewer_may_see_and_settings_only_to_administrators()
    {
        var code = NewCode();
        var adminName = NewName("Admin");
        var admin = await AddUserAsync(adminName, true, (nameof(Lender), nameof(Lender.LenderName), AccessLevels.Update), (nameof(Lender), FieldCatalog.CreateField, AccessLevels.Update));
        var lenderViewer = await AddUserAsync(NewName("LenderViewer"), false, (nameof(Lender), nameof(Lender.LenderCode), AccessLevels.Inquiry));
        var nobody = await AddUserAsync(NewName("Nobody"), false, (nameof(Person), nameof(Person.FirstName), AccessLevels.Inquiry));

        await fixture.AsUser(admin, async db =>
        {
            db.Lenders.Add(new Lender { LenderCode = code, LenderName = "Before" });
            await db.SaveChangesAsync();
            (await db.Lenders.SingleAsync(l => l.LenderCode == code)).LenderName = "After";
            await db.SaveChangesAsync();
        });
        await fixture.AsUser(admin, async (sp, _) =>
        {
            await sp.GetRequiredService<SystemSettingService>().SaveAsync(SystemSettingService.ScraPaidOffDays, "45");
            return 0;
        });

        var asAdmin = await ReportAsync(admin, ActivityReportKind.Control, ActivitySort.Record);
        var mineAdmin = asAdmin.Changes.Where(c => c.UserName == adminName).ToList();
        Assert.Contains(mineAdmin, c => c is { Kind: "Lender", Action: AuditActions.Insert } && c.Subject.StartsWith(code));
        var renamed = Assert.Single(mineAdmin, c => c is { Kind: "Lender", Action: AuditActions.Update });
        Assert.Equal(("Lender Name", "Before", "After"), (renamed.Fields[0].Field, renamed.Fields[0].OldValue, renamed.Fields[0].NewValue));
        var setting = Assert.Single(mineAdmin, c => c.Kind == "System setting");
        Assert.Equal(SystemSettingService.ScraPaidOffDays, setting.Subject);
        Assert.Equal(mineAdmin.Select(c => c.Kind).OrderBy(k => k, StringComparer.Ordinal), mineAdmin.Select(c => c.Kind)); // sorted by kind of record

        var asViewer = await ReportAsync(lenderViewer, ActivityReportKind.Control);
        Assert.Contains(asViewer.Changes, c => c.UserName == adminName && c.Kind == "Lender");
        Assert.DoesNotContain(asViewer.Changes, c => c.Kind == "System setting");

        Assert.False(await CanViewAsync(nobody, ActivityReportKind.Control));
        Assert.Equal(new[] { ActivitySort.User, ActivitySort.Record }, UserActivityReportService.SortsFor(ActivityReportKind.Control));
    }

    [Fact]
    public async Task Security_shows_permission_changes_as_one_line_and_api_keys_without_their_secret()
    {
        var adminName = NewName("Admin");
        var admin = await AddUserAsync(adminName, true);
        var targetName = NewName("Target");
        var target = await AddUserAsync(targetName);
        var plain = await AddUserAsync(NewName("Plain"), false, (nameof(Lender), nameof(Lender.LenderCode), AccessLevels.Inquiry));
        var keyName = NewName("Key");

        await fixture.AsUser(admin, async db =>
        {
            db.UserFieldPermissions.AddRange(
                new UserFieldPermission { UserId = target, EntityName = nameof(Loan), FieldName = nameof(Loan.LoanNumber), Access = AccessLevels.Inquiry },
                new UserFieldPermission { UserId = target, EntityName = nameof(Loan), FieldName = nameof(Loan.LoanStatus), Access = AccessLevels.Update });
            await db.SaveChangesAsync();
        });
        var key = await fixture.AsUser(admin, (sp, _) => sp.GetRequiredService<ApiClientService>().CreateAsync(keyName, "TST"));
        await fixture.AsUser(admin, async (sp, _) =>
        {
            await sp.GetRequiredService<ApiClientService>().DeactivateAsync(keyName);
            return 0;
        });

        var report = await ReportAsync(admin, ActivityReportKind.Security);
        var mine = report.Changes.Where(c => c.UserName == adminName).ToList();
        var permissions = Assert.Single(mine, c => c.Kind == "User's field permissions" && c.Subject == targetName);
        Assert.Equal(2, permissions.Fields.Count);
        Assert.Contains(permissions.Fields, f => f is { Field: "Loan › Loan Number", OldValue: "(none)", NewValue: AccessLevels.Inquiry });
        var added = Assert.Single(mine, c => c is { Kind: "API key", Action: AuditActions.Insert } && c.Subject == keyName);
        Assert.Equal(AuditLogInterceptorMask, added.Fields.Single(f => f.Field == "Key Hash").NewValue);
        Assert.Contains(mine, c => c is { Kind: "API key", Action: AuditActions.Update } && c.Subject == keyName && c.Fields.Any(f => f.Field == "Is Active" && f.NewValue == "False"));
        // The key itself is only ever shown once, when it is made: it is nowhere in the report.
        Assert.DoesNotContain(key, global::System.Text.Encoding.UTF8.GetString(UserActivityReportService.Csv(report)));

        Assert.False(await CanViewAsync(plain, ActivityReportKind.Security));
        Assert.True(await CanViewAsync(admin, ActivityReportKind.Security));
    }

    private const string AuditLogInterceptorMask = "***";

    [Fact]
    public async Task Delinquent_loans_are_listed_most_late_first_with_aging_and_the_last_contact()
    {
        var first = await NewBorrowerLoanAsync(daysPastDue: 130, amountPastDue: 900m);
        var second = await NewBorrowerLoanAsync(first.LenderId, first.TypeCode, daysPastDue: 45, amountPastDue: 300m);
        var third = await NewBorrowerLoanAsync(first.LenderId, first.TypeCode, daysPastDue: 5, amountPastDue: 100m);
        var current = await NewBorrowerLoanAsync(first.LenderId, first.TypeCode); // not past due
        var viewer = await AddUserAsync(NewName("Viewer"), false, (nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Status), AccessLevels.Inquiry));
        var nobody = await AddUserAsync(NewName("Nobody"), false, (nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry));

        // The 130-day loan was called, then charged a late fee (not a contact), and has an email waiting.
        await fixture.AsUser(System, async db =>
        {
            LoanProgramDelinquencyStep Step(int days, string action) => new() { LoanTypeCode = first.TypeCode, DaysLate = days, ActionCode = action };
            var call = Step(30, DelinquencyActionCodes.Call);
            var fee = Step(60, DelinquencyActionCodes.LateFee);
            var email = Step(90, DelinquencyActionCodes.Email);
            db.AddRange(call, fee, email);
            await db.SaveChangesAsync();
            LoanDelinquencyAction Action(LoanProgramDelinquencyStep step, string status, DateOnly? completed, string? outcome) => new()
            {
                LoanId = first.LoanId, DelinquencyStepId = step.DelinquencyStepId, ActionCode = step.ActionCode, DelinquencyDueDate = D(8, 1),
                DaysLateWhenTriggered = step.DaysLate, TriggeredDate = D(10, 1), Status = status, CompletedDate = completed, Outcome = outcome,
            };
            db.AddRange(Action(call, DelinquencyActionStatuses.Done, D(10, 20), "LEFT_MSG"), Action(fee, DelinquencyActionStatuses.Done, D(10, 25), null),
                Action(email, DelinquencyActionStatuses.Pending, null, null));
            await db.SaveChangesAsync();
        });

        Task<DelinquentLoansReport> Get(int? lender, string? type, int min, bool mostLateFirst = true) =>
            fixture.AsUser(viewer, (sp, _) => sp.GetRequiredService<DelinquentLoansReportService>().GetAsync(lender, type, min, mostLateFirst));

        var report = await Get(first.LenderId, null, 1);
        Assert.Equal([130, 45, 5], report.Loans.Select(l => l.DaysPastDue));
        Assert.DoesNotContain(report.Loans, l => l.LoanId == current.LoanId);
        var top = report.Loans[0];
        Assert.Equal((first.Name, first.AccountNumber, first.LoanNumber, first.TypeCode, "Activity test"), (top.BorrowerName, top.AccountNumber, top.LoanNumber, top.LoanTypeCode, top.LoanTypeName));
        Assert.Equal((900m, 100m, 10_000m, PaymentMethods.PaperBill), (top.AmountPastDue, top.ScheduledPayment, top.PrincipalBalance, top.PaymentMethod));
        Assert.Equal((D(10, 20), DelinquencyActionCodes.Call, "LEFT_MSG", 1), (top.LastContactDate, top.LastContactAction, top.LastContactOutcome, top.PendingActions));
        Assert.Equal("2026-10-20 Call, left msg", DelinquentLoansReportService.ContactText(top));
        Assert.Equal("None yet", DelinquentLoansReportService.ContactText(report.Loans[1]));

        var aging = Assert.Single(report.Aging);
        Assert.Equal([1, 1, 0, 0, 1], aging.Buckets.Select(b => b.Loans)); // 5 days, 45 days, 130 days
        Assert.Equal(1_300m, aging.Total.AmountPastDue);
        Assert.Equal(3, aging.Total.Loans);

        Assert.Equal([5, 45, 130], (await Get(first.LenderId, null, 1, mostLateFirst: false)).Loans.Select(l => l.DaysPastDue));
        Assert.Equal([130, 45], (await Get(first.LenderId, first.TypeCode, 30)).Loans.Select(l => l.DaysPastDue));
        Assert.Empty((await Get(first.LenderId, "NOSUCHTYPE", 1)).Loans);

        Assert.StartsWith("%PDF", global::System.Text.Encoding.ASCII.GetString(DelinquentLoansPdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        var csv = global::System.Text.Encoding.UTF8.GetString(DelinquentLoansReportService.Csv(report)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1 + 3, csv.Length);
        Assert.StartsWith("130,", csv[1]);

        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            fixture.AsUser(nobody, (sp, _) => sp.GetRequiredService<DelinquentLoansReportService>().GetAsync(null, null, 1)));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(59, 1)]
    [InlineData(60, 2)]
    [InlineData(90, 3)]
    [InlineData(119, 3)]
    [InlineData(120, 4)]
    [InlineData(900, 4)]
    public void Days_past_due_fall_in_the_aging_buckets(int days, int bucket) =>
        Assert.Equal(bucket, DelinquentLoansReportService.BucketOf(days));
}
