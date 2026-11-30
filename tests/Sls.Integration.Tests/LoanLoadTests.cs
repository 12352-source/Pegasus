using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Integration.Tests;

[Collection(DatabaseCollection.Name)]
public class LoanLoadTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>A random 9-digit SSN, so tests don't collide on the shared database.</summary>
    private static string NewSsn() => Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();

    private sealed record Setup(string LenderCode, string FixedCode, string VariableCode, Guid ScheduleId, int ApiClientId);

    private async Task<Setup> SetUpAsync()
    {
        var lenderCode = NewCode();
        var setup = await fixture.AsUser(System, async (sp, db) =>
        {
            var lender = new Lender { LenderCode = lenderCode, LenderName = "Load test lender" };
            // The rate on 2026-11-01 (the test loans' interest start) is 4.75%.
            var schedule = new VariableRateSchedule
            {
                Label = "Load test " + NewCode(),
                Entries = [new() { StartDate = new(2026, 1, 1), EndDate = new(2026, 10, 31), Rate = 5m }, new() { StartDate = new(2026, 11, 1), Rate = 4.75m }],
            };
            LoanProgram Program(string rateType) => new()
            {
                LoanTypeCode = NewCode(), LoanProgramName = "Load test", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = rateType, DaysToFirstPayment = 30,
                LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            };
            var fixedProgram = Program(RateTypes.Fixed);
            fixedProgram.FixedInterestRate = 5.125m;
            var variableProgram = Program(RateTypes.Variable);
            variableProgram.VariableRateSchedule = schedule;
            db.AddRange(lender, schedule, fixedProgram, variableProgram);
            await db.SaveChangesAsync();
            return (fixedProgram.LoanTypeCode, variableProgram.LoanTypeCode, schedule.VariableRateScheduleId);
        });
        return new Setup(lenderCode, setup.Item1, setup.Item2, setup.Item3, await NewClientAsync(NewCode()));
    }

    /// <summary>A new API key for <paramref name="agency"/>; returns its client id.</summary>
    private async Task<int> NewClientAsync(string agency)
    {
        var key = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().CreateAsync("Test client " + NewCode(), agency));
        return (await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key)))!.ApiClientId;
    }

    private static LoanLoadItem NewLoan(Setup s, string? ssn = null) => new()
    {
        SourceLoanId = "SRC-" + NewCode(),
        LenderCode = s.LenderCode,
        LoanTypeCode = s.FixedCode,
        LoanOpenDate = new DateOnly(2026, 10, 15),
        OriginalPrincipalAmount = 12500m,
        PrincipalBalance = 12500m,
        InterestStartDate = new DateOnly(2026, 11, 1),
        PaymentTerm = new() { ExpectedPaymentAmount = 132.50m, NumberOfPayments = 120 },
        Borrower = new()
        {
            FirstName = "Maria", MiddleInitial = "L", LastName = "Garcia", DateOfBirth = new DateOnly(2001, 4, 17),
            Ssn = ssn ?? NewSsn(), DriverLicense = new() { Number = "G1234567", State = "TX" }, Email = "maria@example.com",
            Addresses = [new() { Type = "MAILING", CountryCode = "US", Line1 = "100 Main St", Line2 = "Apt 4", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
            Phones = [new() { Number = "+15125550100", Type = "M" }],
        },
        References = [new() { FirstName = "Ana", LastName = "Lopez", Phones = [new() { Number = "+12145550123", Type = "H" }] }],
    };

    private Task<LoanLoadResponse> LoadAsync(Setup s, params LoanLoadItem[] loans) =>
        fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanLoadService>()
            .LoadAsync(new LoanLoadRequest { BatchId = "TEST-" + NewCode(), Loans = [.. loans] }, s.ApiClientId));

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var login = $"entry-{Guid.NewGuid():N}@example.test";
        var user = new AppUser { AdLogin = login, DisplayName = login };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private static readonly (string, string, string) LoanEntryPermission = (nameof(LoanLoadBatch), FieldCatalog.CreateField, AccessLevels.Update);

    private Task<LoanLoadResponse> KeyInAsync(int userId, Setup s, LoanLoadItem item) =>
        fixture.AsUser(userId, (sp, _) => sp.GetRequiredService<LoanEntryService>()
            .LoadAsync(new LoanLoadRequest { BatchId = "SCREEN-" + NewCode(), Loans = [item] }, s.ApiClientId));

    [Fact]
    public async Task A_loan_keyed_in_on_the_page_is_loaded_as_the_API_would_and_recorded_as_the_staff_members()
    {
        var s = await SetUpAsync();
        var clerk = await AddUserAsync(LoanEntryPermission); // the one permission, nothing else
        var item = NewLoan(s);

        var first = await KeyInAsync(clerk, s, item);
        var again = await KeyInAsync(clerk, s, item);

        Assert.Equal(LoanLoadStatuses.Loaded, first.Results[0].Status);
        Assert.Equal(LoanLoadStatuses.Duplicate, again.Results[0].Status); // same duplicate protection as the API
        await fixture.AsUser(System, async db =>
        {
            var loan = await db.Loans.Include(l => l.Parties).ThenInclude(p => p.Person)
                .SingleAsync(l => l.LoanNumber == first.Results[0].LoanNumber);
            Assert.Equal(clerk, loan.CreatedByUserId);
            Assert.All(loan.Parties, p => Assert.Equal(clerk, p.Person.CreatedByUserId));
            Assert.NotNull(loan.CurrentPaymentTermId);
            var batches = await db.LoanLoadBatches.Where(b => b.ApiClientId == s.ApiClientId).ToListAsync();
            Assert.All(batches, b => Assert.Equal(clerk, b.CreatedByUserId));
            Assert.All(batches, b => Assert.NotNull(b.CompletedAtUtc));
        });
    }

    [Fact]
    public async Task Keying_in_needs_the_permission_and_it_only_works_through_the_page()
    {
        var s = await SetUpAsync();
        var viewer = await AddUserAsync((nameof(Loan), nameof(Loan.LoanNumber), AccessLevels.Inquiry));
        var refused = NewLoan(s);
        await Assert.ThrowsAsync<FieldPermissionException>(() => KeyInAsync(viewer, s, refused));
        Assert.False(await fixture.AsUser(System, (_, db) => db.Loans.AnyAsync(l => l.SourceLoanId == refused.SourceLoanId)));

        // Straight after a load, in the same session, the clerk still can't add a person any other way.
        var clerk = await AddUserAsync(LoanEntryPermission);
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(clerk, async (sp, db) =>
        {
            await sp.GetRequiredService<LoanEntryService>().LoadAsync(new LoanLoadRequest { BatchId = "SCREEN-" + NewCode(), Loans = [NewLoan(s)] }, s.ApiClientId);
            db.People.Add(new Person { AccountNumber = "9999999999", FirstName = "Not", LastName = "Allowed" });
            await db.SaveChangesAsync();
            return 0;
        }));
    }

    [Fact]
    public async Task A_valid_loan_is_loaded_with_its_people_numbers_and_due_date()
    {
        var s = await SetUpAsync();
        var item = NewLoan(s);
        var response = await LoadAsync(s, item);

        var result = Assert.Single(response.Results);
        Assert.Equal(LoanLoadStatuses.Loaded, result.Status);
        Assert.Empty(result.Errors);
        Assert.True(Luhn.IsValid(result.LoanNumber!) && result.LoanNumber!.Length == 8);
        Assert.True(Luhn.IsValid(result.BorrowerAccountNumber!) && result.BorrowerAccountNumber!.Length == 10);

        await fixture.AsUser(System, async (sp, db) =>
        {
            var loan = await db.Loans.AsNoTracking().Include(l => l.Parties).ThenInclude(p => p.Person).ThenInclude(p => p.Addresses)
                .Include(l => l.CurrentPaymentTerm).SingleAsync(l => l.SourceLoanId == item.SourceLoanId);
            Assert.Equal(LoanStatuses.Active, loan.LoanStatus);
            Assert.Equal((PaymentMethods.PaperBill, (string?)null, (byte[]?)null), (loan.PaymentMethod, loan.AchRoutingNumber, loan.AchAccountNumber)); // Q-13
            Assert.Equal((DateOnly?)new DateOnly(2026, 12, 1), loan.NextPaymentDueDate); // Nov 1 + 30 days
            Assert.Equal((byte?)1, loan.PaymentDueDay);
            // $132.50 × 120 doesn't pay off $12,500 at 5.125%, so the payment was raised (Q-88).
            var term = loan.CurrentPaymentTerm!;
            Assert.Equal((120, new DateOnly(2026, 12, 1), DisclosureStatuses.Pending), (term.NumberOfPayments, term.FirstPaymentDueDate, term.DisclosureStatus));
            Assert.True(term.ExpectedPaymentAmount > 132.50m);
            Assert.Equal(new LoadedPaymentTerm(term.ExpectedPaymentAmount, 120, new DateOnly(2026, 12, 1)), result.PaymentTerm);
            Assert.Equal("loans[0].paymentTerm.expectedPaymentAmount", Assert.Single(result.Warnings).Field);
            Assert.Equal(System, loan.CreatedByUserId);

            var borrower = Assert.Single(loan.Parties, p => p.Role == PartyRoles.Borrower).Person;
            Assert.Equal(item.Borrower!.Ssn, sp.GetRequiredService<ISensitiveDataProtector>().Unprotect(borrower.Ssn!));
            Assert.Equal(item.Borrower.Ssn![^4..], borrower.SsnLast4);
            Assert.Equal(sp.GetRequiredService<ISsnHasher>().Hash(item.Borrower.Ssn), borrower.SsnHmac);
            Assert.True(Assert.Single(borrower.Addresses).IsPrimary);
            var reference = Assert.Single(loan.Parties, p => p.Role == PartyRoles.Reference);
            Assert.Equal(1, reference.Sequence);

            var log = await db.LoanLoadResults.AsNoTracking().Include(r => r.Batch).SingleAsync(r => r.SourceLoanId == item.SourceLoanId);
            Assert.Equal((LoanLoadStatuses.Loaded, loan.LoanId, 1, s.ApiClientId), (log.Status, log.LoanId, log.Batch.LoadedCount, log.Batch.ApiClientId));
            Assert.NotNull(log.Batch.CompletedAtUtc);

            // Q-83: the opening principal is in the transaction journal, so the cash/non-cash check can explain it.
            var load = await db.LoanTransactions.AsNoTracking().SingleAsync(t => t.LoanId == loan.LoanId);
            Assert.Equal((TransactionTypes.Load, 12500m, 0m), (load.TransactionType, load.PrincipalChange, load.InterestChange));

            // The SSN appears nowhere in the audit trail.
            Assert.False(await db.AuditLogs.AnyAsync(a => a.NewValue!.Contains(item.Borrower.Ssn) || a.OldValue!.Contains(item.Borrower.Ssn)));
            return 0;
        });
    }

    [Fact]
    public async Task Terms_are_optional_and_are_worked_out_so_they_pay_off_the_loan()
    {
        var s = await SetUpAsync();
        var none = NewLoan(s);
        none.PaymentTerm = null;
        var small = NewLoan(s);
        small.PrincipalBalance = small.OriginalPrincipalAmount = 1_000m; // the level payment would be under the $50 minimum
        small.PaymentTerm = new() { NumberOfPayments = 120 };
        var generous = NewLoan(s);
        generous.PaymentTerm = new() { ExpectedPaymentAmount = 500m, NumberOfPayments = 120 };

        var results = (await LoadAsync(s, none, small, generous)).Results;
        Assert.All(results, r => Assert.Equal(LoanLoadStatuses.Loaded, r.Status));

        // Nothing sent: the program's maximum term and the level payment.
        Assert.Equal(120, results[0].PaymentTerm!.NumberOfPayments);
        Assert.Equal(["loans[0].paymentTerm.numberOfPayments", "loans[0].paymentTerm.expectedPaymentAmount"], results[0].Warnings.Select(w => w.Field));
        // A level payment under the minimum: the minimum, for only as many payments as it takes.
        Assert.Equal(50m, results[1].PaymentTerm!.ExpectedPaymentAmount);
        Assert.InRange(results[1].PaymentTerm!.NumberOfPayments, 20, 23);
        // More than enough: kept as sent, with a warning that it pays off early.
        Assert.Equal((500m, 120), (results[2].PaymentTerm!.ExpectedPaymentAmount, results[2].PaymentTerm!.NumberOfPayments));
        Assert.Contains("pays off the loan in", Assert.Single(results[2].Warnings).Message);

        // The repayment disclosure's figures are saved with the term.
        var term = await fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().SingleAsync(t => t.Loan.SourceLoanId == none.SourceLoanId));
        Assert.Equal(term.TotalOfPayments - 12_500m, term.FinanceCharge);
        Assert.True(term.FinalPaymentAmount <= term.ExpectedPaymentAmount);
        Assert.InRange(term.AnnualPercentageRate!.Value, 5.0m, 5.25m);
    }

    [Fact]
    public async Task The_academic_period_is_optional_unless_the_program_requires_it_and_is_a_month_and_year()
    {
        var s = await SetUpAsync();

        // Optional where the program doesn't require it: a loan without one loads, and one with one keeps it as the first of each month.
        var without = NewLoan(s);
        var withPeriod = NewLoan(s);
        (withPeriod.AcademicPeriodStart, withPeriod.AcademicPeriodEnd) = ("2025-09", "2026-05");
        var loaded = await LoadAsync(s, without, withPeriod);
        Assert.All(loaded.Results, r => Assert.Equal(LoanLoadStatuses.Loaded, r.Status));
        await fixture.AsUser(System, async (sp, db) =>
        {
            Assert.Null((await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == without.SourceLoanId)).AcademicPeriodStart);
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == withPeriod.SourceLoanId);
            Assert.Equal((new DateOnly(2025, 9, 1), new DateOnly(2026, 5, 1)), (loan.AcademicPeriodStart, loan.AcademicPeriodEnd));
            return 0;
        });

        // A bad month, an end before the start.
        var bad = NewLoan(s);
        (bad.AcademicPeriodStart, bad.AcademicPeriodEnd) = ("September 2025", "2026-13");
        var backwards = NewLoan(s);
        (backwards.AcademicPeriodStart, backwards.AcademicPeriodEnd) = ("2026-05", "2025-09");
        var rejected = await LoadAsync(s, bad, backwards);
        Assert.All(rejected.Results, r => Assert.Equal(LoanLoadStatuses.Rejected, r.Status));
        Assert.Contains(rejected.Results[0].Errors, e => e.Field == "loans[0].academicPeriodStart" && e.Message.Contains("yyyy-MM"));
        Assert.Contains(rejected.Results[0].Errors, e => e.Field == "loans[0].academicPeriodEnd");
        Assert.Contains(rejected.Results[1].Errors, e => e.Field == "loans[1].academicPeriodEnd" && e.Message.Contains("before"));

        // Required by the program: missing is refused.
        await fixture.AsUser(System, async (sp, db) =>
        {
            (await db.LoanPrograms.SingleAsync(p => p.LoanTypeCode == s.FixedCode)).AcademicPeriodRequired = true;
            await db.SaveChangesAsync();
            return 0;
        });
        var missing = await LoadAsync(s, NewLoan(s));
        var result = Assert.Single(missing.Results);
        Assert.Equal(LoanLoadStatuses.Rejected, result.Status);
        Assert.Contains(result.Errors, e => e.Field == "loans[0].academicPeriodStart" && e.Message.Contains("required"));
        Assert.Contains(result.Errors, e => e.Field == "loans[0].academicPeriodEnd" && e.Message.Contains("required"));
    }

    [Fact]
    public async Task A_first_due_date_on_the_29th_to_31st_moves_to_the_1st()
    {
        var s = await SetUpAsync();
        var item = NewLoan(s);
        item.InterestStartDate = new DateOnly(2026, 10, 31); // + 30 days = Nov 30
        Assert.Equal(LoanLoadStatuses.Loaded, (await LoadAsync(s, item)).Results[0].Status);

        var loan = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == item.SourceLoanId));
        Assert.Equal((new DateOnly(2026, 12, 1), (byte)1), (loan.NextPaymentDueDate, loan.PaymentDueDay));
    }

    [Fact]
    public async Task Resending_a_loan_is_a_duplicate_with_its_original_numbers()
    {
        var s = await SetUpAsync();
        var item = NewLoan(s);
        var first = (await LoadAsync(s, item)).Results[0];
        var again = await LoadAsync(s, item);

        var second = Assert.Single(again.Results);
        Assert.Equal((LoanLoadStatuses.Duplicate, first.LoanNumber, first.BorrowerAccountNumber), (second.Status, second.LoanNumber, second.BorrowerAccountNumber));
        Assert.Equal((1, 0, 1), (again.Received, again.Loaded, again.Duplicates));
        Assert.Equal(1, await fixture.AsUser(System, (_, db) => db.Loans.CountAsync(l => l.SourceLoanId == item.SourceLoanId)));
    }

    [Fact]
    public async Task Each_loan_records_its_agency_and_source_ids_are_unique_only_within_an_agency()
    {
        var s = await SetUpAsync();
        var agencyA = "A" + NewCode()[..9];
        var agencyB = "B" + NewCode()[..9];
        var clientA = await NewClientAsync(agencyA);
        var replacementKeyA = await NewClientAsync(agencyA); // same agency, new key
        var clientB = await NewClientAsync(agencyB);
        var item = NewLoan(s);

        Task<LoanLoadResponse> From(int client) => fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanLoadService>()
            .LoadAsync(new LoanLoadRequest { BatchId = "AGENCY", Loans = [item] }, client));

        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientA)).Results[0].Status);
        Assert.Equal(LoanLoadStatuses.Duplicate, (await From(replacementKeyA)).Results[0].Status);
        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientB)).Results[0].Status); // another agency's loan with the same ID

        var agencies = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().Where(l => l.SourceLoanId == item.SourceLoanId)
            .OrderBy(l => l.SourceAgencyCode).Select(l => l.SourceAgencyCode).ToListAsync());
        Assert.Equal([agencyA, agencyB], agencies);
    }

    [Fact]
    public async Task A_source_account_number_is_optional_and_unique_only_within_an_agency()
    {
        var s = await SetUpAsync();
        var clientA = await NewClientAsync("A" + NewCode()[..9]);
        var clientB = await NewClientAsync("B" + NewCode()[..9]);
        var number = "ACCT-" + NewCode();
        LoanLoadItem WithNumber(string? n) { var item = NewLoan(s); item.SourceAccountNumber = n; return item; }

        Task<LoanLoadItemResult> From(int client, LoanLoadItem item) => fixture.AsUser(System, async (sp, _) => (await sp.GetRequiredService<LoanLoadService>()
            .LoadAsync(new LoanLoadRequest { BatchId = "ACCOUNT", Loans = [item] }, client)).Results[0]);

        var first = WithNumber($"  {number} ");
        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientA, first)).Status);
        Assert.Equal(LoanLoadStatuses.Duplicate, (await From(clientA, first)).Status); // resending the same loan is still safe

        var clash = await From(clientA, WithNumber(number)); // a different loan with the same number
        Assert.Equal(LoanLoadStatuses.Rejected, clash.Status);
        Assert.Equal("loans[0].sourceAccountNumber", Assert.Single(clash.Errors).Field);

        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientB, WithNumber(number))).Status); // another agency may use it
        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientA, WithNumber(null))).Status);  // many loans can leave it blank
        Assert.Equal(LoanLoadStatuses.Loaded, (await From(clientA, WithNumber(" "))).Status);

        var tooLong = await From(clientA, WithNumber(new string('9', 51)));
        Assert.Equal("loans[0].sourceAccountNumber", Assert.Single(tooLong.Errors).Field);

        var stored = await fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().Where(l => l.SourceLoanId == first.SourceLoanId)
            .Select(l => l.SourceAccountNumber).SingleAsync());
        Assert.Equal(number, stored); // trimmed
    }

    [Fact]
    public async Task An_SSN_match_counts_when_the_name_agrees_even_with_another_date_of_birth()
    {
        var s = await SetUpAsync();
        var ssn = NewSsn();
        var first = (await LoadAsync(s, NewLoan(s, ssn))).Results[0];

        var second = NewLoan(s, ssn);
        second.Borrower!.FirstName = " maria ";
        second.Borrower.LastName = "GAR-CIA";
        second.Borrower.DateOfBirth = new DateOnly(1990, 1, 1);
        var result = (await LoadAsync(s, second)).Results[0];

        Assert.Equal((LoanLoadStatuses.Loaded, first.BorrowerAccountNumber), (result.Status, result.BorrowerAccountNumber));
    }

    [Fact]
    public async Task An_SSN_on_file_for_someone_else_is_refused_and_nothing_is_saved()
    {
        var s = await SetUpAsync();
        var ssn = NewSsn();
        await LoadAsync(s, NewLoan(s, ssn));

        var typo = NewLoan(s, ssn);
        typo.Borrower!.FirstName = "Sam";
        typo.Borrower.LastName = "Jones";
        typo.Borrower.DateOfBirth = new DateOnly(1985, 6, 30);
        var result = (await LoadAsync(s, typo)).Results[0];

        Assert.Equal(LoanLoadStatuses.Rejected, result.Status);
        Assert.Null(result.BorrowerAccountNumber);
        var error = Assert.Single(result.Errors);
        Assert.Equal("loans[0].borrower.ssn", error.Field);
        Assert.DoesNotContain(ssn, error.Message);
        Assert.False(await fixture.AsUser(System, (_, db) => db.Loans.AnyAsync(l => l.SourceLoanId == typo.SourceLoanId)));
        Assert.False(await fixture.AsUser(System, (_, db) => db.People.AnyAsync(p => p.LastName == "Jones")));
    }

    [Fact]
    public async Task An_existing_borrower_is_linked_and_left_unchanged()
    {
        var s = await SetUpAsync();
        var ssn = NewSsn();
        var first = (await LoadAsync(s, NewLoan(s, ssn))).Results[0];

        var second = NewLoan(s, ssn);
        second.Borrower!.FirstName = "Changed";
        second.Borrower.Addresses = [new() { Line1 = "1 Other Rd", City = "Houston", StateProvince = "TX", PostalCode = "77001" }];
        var result = (await LoadAsync(s, second)).Results[0];

        Assert.Equal((LoanLoadStatuses.Loaded, first.BorrowerAccountNumber), (result.Status, result.BorrowerAccountNumber)); // matched by date of birth
        var person = await fixture.AsUser(System, (_, db) => db.People.AsNoTracking().Include(p => p.Addresses)
            .SingleAsync(p => p.AccountNumber == first.BorrowerAccountNumber));
        Assert.Equal("Maria", person.FirstName);
        Assert.Equal("100 Main St", Assert.Single(person.Addresses).AddressLine1);
    }

    [Fact]
    public async Task A_bad_loan_is_rejected_with_field_paths_and_the_rest_still_load()
    {
        var s = await SetUpAsync();
        var bad = NewLoan(s);
        var badSsn = "12345678"; // 8 digits
        bad.Borrower!.Ssn = badSsn;
        bad.PaymentTerm!.ExpectedPaymentAmount = 10m;            // below the $50 minimum
        bad.PaymentTerm.NumberOfPayments = 121;                  // above the 120 maximum
        bad.Borrower.Addresses![0].PostalCode = "7870";
        bad.Cosigner = new() { FirstName = "Same", LastName = "Person", Ssn = badSsn };
        var good = NewLoan(s);

        var response = await LoadAsync(s, bad, good);

        Assert.Equal((2, 1, 1), (response.Received, response.Loaded, response.Rejected));
        var rejected = response.Results[0];
        Assert.Equal(LoanLoadStatuses.Rejected, rejected.Status);
        var fields = rejected.Errors.Select(e => e.Field).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "loans[0].borrower.ssn", "loans[0].paymentTerm.expectedPaymentAmount", "loans[0].paymentTerm.numberOfPayments",
            "loans[0].borrower.addresses[0].postalCode",
            "loans[0].cosigner.ssn",
        }, fields);
        Assert.DoesNotContain(rejected.Errors, e => e.Message.Contains(badSsn));
        Assert.Equal(LoanLoadStatuses.Loaded, response.Results[1].Status);

        var log = await fixture.AsUser(System, (_, db) => db.LoanLoadResults.AsNoTracking().SingleAsync(r => r.SourceLoanId == bad.SourceLoanId));
        Assert.Contains("loans[0].borrower.ssn", log.Errors);
        Assert.DoesNotContain(badSsn, log.Errors);
    }

    private Task<Loan> GetLoanAsync(LoanLoadItem item) =>
        fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.SourceLoanId == item.SourceLoanId));

    [Fact]
    public async Task The_rate_comes_from_the_program_and_stays_with_the_loan()
    {
        var s = await SetUpAsync();
        var fixedLoan = NewLoan(s);
        var variableLoan = NewLoan(s);
        variableLoan.LoanTypeCode = s.VariableCode;                   // starts 2026-11-01: 4.75%
        var earlierVariable = NewLoan(s);
        earlierVariable.LoanTypeCode = s.VariableCode;
        earlierVariable.InterestStartDate = new DateOnly(2026, 10, 15); // the earlier entry: 5%
        var beforeSchedule = NewLoan(s);
        beforeSchedule.LoanTypeCode = s.VariableCode;
        beforeSchedule.InterestStartDate = new DateOnly(2025, 12, 1);   // no rate yet

        var results = (await LoadAsync(s, fixedLoan, variableLoan, earlierVariable, beforeSchedule)).Results;

        Assert.Equal([LoanLoadStatuses.Loaded, LoanLoadStatuses.Loaded, LoanLoadStatuses.Loaded, LoanLoadStatuses.Rejected], results.Select(r => r.Status));
        Assert.Contains(results[3].Errors, e => e.Field == "loans[3].loanTypeCode" && e.Message.Contains("no rate for the interest start date"));

        var f = await GetLoanAsync(fixedLoan);
        Assert.Equal((RateTypes.Fixed, 5.125m, (Guid?)null), (f.RateType, f.CurrentInterestRate, f.VariableRateScheduleId));
        var v = await GetLoanAsync(variableLoan);
        Assert.Equal((RateTypes.Variable, 4.75m, (Guid?)s.ScheduleId), (v.RateType, v.CurrentInterestRate, v.VariableRateScheduleId));
        Assert.Equal(5m, (await GetLoanAsync(earlierVariable)).CurrentInterestRate);

        // Locked in at load: changing the program later doesn't change the loan (Q-58).
        await fixture.AsUser(System, db => db.LoanPrograms.Where(p => p.LoanTypeCode == s.FixedCode)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.FixedInterestRate, 6m)));
        Assert.Equal(5.125m, (await GetLoanAsync(fixedLoan)).CurrentInterestRate);
        var later = NewLoan(s);
        await LoadAsync(s, later);
        Assert.Equal(6m, (await GetLoanAsync(later)).CurrentInterestRate);
    }

    [Fact]
    public async Task A_program_without_a_rate_or_with_a_disallowed_zero_rate_rejects_loans()
    {
        var s = await SetUpAsync();
        await fixture.AsUser(System, db => db.LoanPrograms.Where(p => p.LoanTypeCode == s.FixedCode)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.FixedInterestRate, (decimal?)null)));
        var noRate = (await LoadAsync(s, NewLoan(s))).Results[0];
        Assert.Contains(noRate.Errors, e => e.Message.Contains("no fixed interest rate"));

        await fixture.AsUser(System, db => db.LoanPrograms.Where(p => p.LoanTypeCode == s.FixedCode)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.FixedInterestRate, 0m)));
        var zero = (await LoadAsync(s, NewLoan(s))).Results[0];
        Assert.Contains(zero.Errors, e => e.Message.Contains("0%"));
    }

    [Fact]
    public void Batches_must_have_an_id_and_1_to_500_loans()
    {
        Assert.Contains(LoanLoadService.CheckBatch(new LoanLoadRequest { Loans = [new()] }), e => e.Field == "batchId");
        Assert.Contains(LoanLoadService.CheckBatch(new LoanLoadRequest { BatchId = "B", Loans = [] }), e => e.Field == "loans");
        Assert.Contains(LoanLoadService.CheckBatch(new LoanLoadRequest { BatchId = "B", Loans = [.. Enumerable.Range(0, 501).Select(_ => new LoanLoadItem())] }), e => e.Field == "loans");
        Assert.Empty(LoanLoadService.CheckBatch(new LoanLoadRequest { BatchId = "B", Loans = [new()] }));
    }

    [Fact]
    public async Task Api_keys_work_until_switched_off_and_only_their_hash_is_stored()
    {
        var name = "Key test " + NewCode();
        var key = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().CreateAsync(name, "keytest"));

        Assert.StartsWith("sls_", key);
        Assert.NotNull(await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key)));
        Assert.Null(await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key + "x")));

        var stored = await fixture.AsUser(System, (_, db) => db.ApiClients.AsNoTracking().SingleAsync(c => c.Name == name));
        Assert.Equal(ApiKeys.Hash(key), stored.KeyHash);
        Assert.NotNull(stored.LastUsedAtUtc);

        await fixture.AsUser(System, async (sp, _) => { await sp.GetRequiredService<ApiClientService>().DeactivateAsync(name); return 0; });
        Assert.Null(await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key)));
    }
}
