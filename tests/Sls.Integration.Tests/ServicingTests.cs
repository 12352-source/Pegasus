using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

[Collection(DatabaseCollection.Name)]
public class ServicingTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static string NewSsn() => Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();

    private sealed record Loaded(int LoanId, int BorrowerId, string Ssn, string LoanTypeCode);

    /// <summary>Loads one loan (5% fixed program, lender ACH discount 0.25%) through the real loan load.</summary>
    private async Task<Loaded> LoadLoanAsync(decimal rate = 5m)
    {
        var lenderCode = NewCode();
        var typeCode = NewCode();
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender { LenderCode = lenderCode, LenderName = "Servicing test", AchRateDiscount = 0.25m };
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = typeCode, LoanProgramName = "Servicing test", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = rate, ZeroRateAllowed = true,
                DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            });
            await db.SaveChangesAsync();
        });
        var ssn = NewSsn();
        var sourceId = "SVC-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var key = await sp.GetRequiredService<ApiClientService>().CreateAsync("Servicing " + NewCode(), "SVC");
            var client = await sp.GetRequiredService<ApiClientService>().AuthenticateAsync(key);
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "SVC",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode, LoanTypeCode = typeCode, LoanOpenDate = new(2026, 10, 1),
                        OriginalPrincipalAmount = 1000m, PrincipalBalance = 1000m, InterestStartDate = new(2026, 10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = 100m, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Pat", LastName = "Servicing" + NewCode()[..5], DateOfBirth = new(1999, 5, 6), Ssn = ssn,
                            Addresses = [new() { Line1 = "1 First St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        return await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.AsNoTracking().Include(l => l.Parties).SingleAsync(l => l.SourceLoanId == sourceId);
            return new Loaded(loan.LoanId, loan.Parties.Single(p => p.Role == PartyRoles.Borrower).PersonId, ssn, typeCode);
        });
    }

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var login = $"svc-{Guid.NewGuid():N}@example.test";
        var user = new AppUser { AdLogin = login, DisplayName = login };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    /// <summary>A user with the most allowed on every field of these entities.</summary>
    private Task<int> AddFullUserAsync(params Type[] entities) => AddUserAsync(entities
        .SelectMany(t => FieldCatalog.Find(t.Name)!.Fields).Select(f => (f.Entity, f.Field, f.MaxAccess)).ToArray());

    private Task<T> As<T>(int userId, Func<IServiceProvider, Task<T>> action) => fixture.AsUser(userId, (sp, _) => action(sp));

    private Task<Loan> GetLoanAsync(int loanId) => fixture.AsUser(System, (_, db) => db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loanId));

    [Fact]
    public async Task People_are_found_by_full_ssn_last_4_name_and_birth_date()
    {
        var loaded = await LoadLoanAsync();
        var user = await AddFullUserAsync(typeof(Person));
        var person = await fixture.AsUser(System, (_, db) => db.People.AsNoTracking().SingleAsync(p => p.PersonId == loaded.BorrowerId));

        async Task<List<PersonSummary>> Find(PersonSearch s) => await As(user, sp => sp.GetRequiredService<PersonService>().SearchAsync(s));

        Assert.Single(await Find(new(null, null, null, loaded.Ssn, null)), p => p.PersonId == loaded.BorrowerId);
        Assert.Single(await Find(new(null, null, null, $"{loaded.Ssn[..3]}-{loaded.Ssn[3..5]}-{loaded.Ssn[5..]}", null)), p => p.PersonId == loaded.BorrowerId);
        Assert.Contains(await Find(new(null, null, null, loaded.Ssn[^4..], null)), p => p.PersonId == loaded.BorrowerId);
        Assert.Single(await Find(new(null, person.LastName, "Pa", null, new DateOnly(1999, 5, 6))), p => p.PersonId == loaded.BorrowerId);
        Assert.Single(await Find(new(person.AccountNumber, null, null, null, null)));

        // Without access to the SSN field, searching by it is refused.
        var nameOnly = await AddUserAsync((nameof(Person), nameof(Person.LastName), AccessLevels.Inquiry));
        await Assert.ThrowsAsync<ValidationException>(() => As(nameOnly, sp => sp.GetRequiredService<PersonService>().SearchAsync(new(null, null, null, loaded.Ssn, null))));
    }

    [Fact]
    public async Task Revealing_an_ssn_needs_view_access_and_is_recorded()
    {
        var loaded = await LoadLoanAsync();
        var viewer = await AddUserAsync((nameof(Person), nameof(Person.Ssn), AccessLevels.Inquiry));
        var outsider = await AddUserAsync((nameof(Person), nameof(Person.LastName), AccessLevels.Inquiry));

        var ssn = await As(viewer, sp => sp.GetRequiredService<RevealService>().RevealAsync<Person>(loaded.BorrowerId, nameof(Person.Ssn)));
        Assert.Equal(loaded.Ssn, ssn);
        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            As(outsider, sp => sp.GetRequiredService<RevealService>().RevealAsync<Person>(loaded.BorrowerId, nameof(Person.Ssn))));

        var audit = await fixture.AsUser(System, (_, db) => db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == "People" && a.RecordKey == loaded.BorrowerId.ToString() && a.Action == AuditActions.Reveal).ToListAsync());
        var row = Assert.Single(audit);
        Assert.Equal((viewer, nameof(Person.Ssn), (string?)null, (string?)null), (row.UserId, row.FieldName, row.OldValue, row.NewValue));
    }

    [Fact]
    public async Task Changing_an_ssn_updates_its_fingerprint_and_refuses_one_already_on_file()
    {
        var first = await LoadLoanAsync();
        var second = await LoadLoanAsync();
        // Update on the SSN only: the fingerprint and last 4 change with it.
        var user = await AddUserAsync((nameof(Person), nameof(Person.Ssn), AccessLevels.Update), (nameof(Person), nameof(Person.FirstName), AccessLevels.Inquiry));
        var newSsn = NewSsn();

        await As(user, async sp =>
        {
            var people = sp.GetRequiredService<PersonService>();
            var person = (await people.GetAsync(first.BorrowerId))!;
            await people.SaveAsync(person, new SecretChange(false, newSsn), SecretChange.None);
            return 0;
        });
        var found = await As(user, sp => sp.GetRequiredService<PersonService>().SearchAsync(new(null, null, null, newSsn, null)));
        Assert.Single(found, p => p.PersonId == first.BorrowerId && p.SsnLast4 == newSsn[^4..]);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => As(user, async sp =>
        {
            var people = sp.GetRequiredService<PersonService>();
            await people.SaveAsync((await people.GetAsync(second.BorrowerId))!, new SecretChange(false, newSsn), SecretChange.None);
            return 0;
        }));
        Assert.Contains("already has this SSN", ex.Message);
    }

    [Fact]
    public async Task Marking_an_address_primary_unmarks_the_old_one()
    {
        var loaded = await LoadLoanAsync();
        var user = await AddFullUserAsync(typeof(PersonAddress));
        await As(user, async sp =>
        {
            await sp.GetRequiredService<PersonService>().SaveAddressAsync(new PersonAddress
            {
                PersonId = loaded.BorrowerId, AddressLine1 = "2 Second St", City = "Dallas", StateProvince = "TX", PostalCode = "75201", IsPrimary = true,
            });
            return 0;
        });
        var addresses = await fixture.AsUser(System, (_, db) => db.PersonAddresses.AsNoTracking().Where(a => a.PersonId == loaded.BorrowerId).ToListAsync());
        Assert.Equal(2, addresses.Count);
        Assert.Equal("2 Second St", Assert.Single(addresses, a => a.IsPrimary).AddressLine1);
    }

    [Fact]
    public async Task Balances_and_due_dates_cannot_be_typed_over()
    {
        var loaded = await LoadLoanAsync();
        var user = await AddUserAsync(
            (nameof(Loan), nameof(Loan.PrincipalBalance), AccessLevels.Update), // capped to view only (Q-59)
            (nameof(Loan), nameof(Loan.NextPaymentDueDate), AccessLevels.Update),
            (nameof(Loan), nameof(Loan.LoanClosedDate), AccessLevels.Update));
        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(Loan), nameof(Loan.PrincipalBalance)));

        await As(user, async sp =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            var loan = (await loans.GetAsync(loaded.LoanId))!.Loan;
            loan.PrincipalBalance = 1m;                         // ignored: view only
            loan.NextPaymentDueDate = new DateOnly(2030, 1, 1); // ignored: view only
            loan.LoanClosedDate = new DateOnly(2027, 1, 1);     // saved
            await loans.SaveAsync(loan);
            return 0;
        });
        var saved = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((1000m, new DateOnly(2026, 11, 1), (DateOnly?)new DateOnly(2027, 1, 1)), (saved.PrincipalBalance, saved.NextPaymentDueDate, saved.LoanClosedDate));

        // And going around the page doesn't work either: the save-time check refuses it.
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(user, async db =>
        {
            (await db.Loans.SingleAsync(l => l.LoanId == loaded.LoanId)).PrincipalBalance = 1m;
            await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task A_status_change_records_its_date()
    {
        var loaded = await LoadLoanAsync();
        var user = await AddUserAsync((nameof(Loan), nameof(Loan.LoanStatus), AccessLevels.Update));
        await As(user, async sp =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            var loan = (await loans.GetAsync(loaded.LoanId))!.Loan;
            loan.LoanStatus = LoanStatuses.Closed;
            await loans.SaveAsync(loan);
            return 0;
        });
        var saved = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((LoanStatuses.Closed, DateOnly.FromDateTime(DateTime.UtcNow)), (saved.LoanStatus, saved.LoanStatusDate));
    }

    [Fact]
    public async Task Ach_sign_up_takes_the_discount_off_and_leaving_puts_it_back()
    {
        var loaded = await LoadLoanAsync(rate: 5m);
        var user = await AddUserAsync(
            (nameof(Loan), nameof(Loan.PaymentMethod), AccessLevels.Update),
            (nameof(Loan), nameof(Loan.AchRoutingNumber), AccessLevels.Update),
            (nameof(Loan), nameof(Loan.AchAccountNumber), AccessLevels.Update));

        async Task Do(Func<LoanService, Loan, Task> action) => await As(user, async sp =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            await action(loans, (await loans.GetAsync(loaded.LoanId))!.Loan);
            return 0;
        });

        await Do((s, l) => s.SignUpAchAsync(l.LoanId, l.RowVersion, "021000021", "123456789012"));
        var onAch = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((PaymentMethods.Ach, 4.75m, 0.25m, "021000021"), (onAch.PaymentMethod, onAch.CurrentInterestRate, onAch.AchRateDiscountApplied, onAch.AchRoutingNumber));

        // New bank details don't take the discount off twice.
        await Do((s, l) => s.SignUpAchAsync(l.LoanId, l.RowVersion, "011000015", "999988887777"));
        Assert.Equal(4.75m, (await GetLoanAsync(loaded.LoanId)).CurrentInterestRate);

        await Do((s, l) => s.LeaveAchAsync(l.LoanId, l.RowVersion));
        var offAch = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((PaymentMethods.PaperBill, 5m, 0m, (string?)null, (byte[]?)null),
            (offAch.PaymentMethod, offAch.CurrentInterestRate, offAch.AchRateDiscountApplied, offAch.AchRoutingNumber, offAch.AchAccountNumber));

        // Without Update on the bank details, sign-up is refused.
        var viewer = await AddUserAsync((nameof(Loan), nameof(Loan.PaymentMethod), AccessLevels.Update));
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(viewer, async sp =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            var l = (await loans.GetAsync(loaded.LoanId))!.Loan;
            await loans.SignUpAchAsync(l.LoanId, l.RowVersion, "021000021", "123456789012");
            return 0;
        }));
    }

    [Fact]
    public async Task The_discount_never_takes_the_rate_below_zero()
    {
        var loaded = await LoadLoanAsync(rate: 0.1m);
        var user = await AddFullUserAsync(typeof(Loan));
        await As(user, async sp =>
        {
            var loans = sp.GetRequiredService<LoanService>();
            var l = (await loans.GetAsync(loaded.LoanId))!.Loan;
            await loans.SignUpAchAsync(l.LoanId, l.RowVersion, "021000021", "123456789012");
            return 0;
        });
        var loan = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((0m, 0.1m), (loan.CurrentInterestRate, loan.AchRateDiscountApplied)); // only 0.1% could come off, so only 0.1% goes back
    }

    private Task<TermSaved> SaveTermAsync(int user, PaymentTerm term) => As(user, async sp =>
    {
        var terms = sp.GetRequiredService<PaymentTermService>();
        return await terms.SaveAsync(term, (await terms.GetAsync(term.LoanId))!.LoanRowVersion);
    });

    [Fact]
    public async Task A_new_payment_term_follows_program_limits_and_must_pay_off_the_loan()
    {
        var loaded = await LoadLoanAsync(); // $1,000 at 5%, $100 from 2026-11-01
        var user = await AddFullUserAsync(typeof(PaymentTerm), typeof(Loan));

        var badTerm = await Assert.ThrowsAsync<ValidationException>(() => SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 10m, NumberOfPayments = 200,
            EffectiveDate = new(2027, 1, 1), FirstPaymentDueDate = new(2027, 1, 30),
        }));
        Assert.Equal(2, badTerm.Problems.Count); // minimum payment, day 1-28

        // $50 a month from Feb 2027 for 12 payments leaves money owing: refused, with what would pay it off.
        var tooShort = await Assert.ThrowsAsync<ValidationException>(() => SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 50m, NumberOfPayments = 12, EffectiveDate = new(2026, 11, 4), FirstPaymentDueDate = new(2027, 2, 1),
        }));
        Assert.Contains("don't pay off the loan", tooShort.Message);
        Assert.Contains("payments of $50.00", tooShort.Message);

        // The loan's 3 payments of $100 (Nov–Jan) and then 18 of $75 pay off well early: saved, with a warning.
        var saved = await SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 75m, NumberOfPayments = 18, EffectiveDate = new(2026, 11, 4), FirstPaymentDueDate = new(2027, 2, 1),
        });
        Assert.Contains("pay off the loan early", saved.Warning);
        var term = await fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().SingleAsync(t => t.PaymentTermId == saved.PaymentTermId));
        Assert.Equal(DisclosureStatuses.Pending, term.DisclosureStatus);
        // Simple interest, about the note rate. A little above it: $1,000 at 5% is $0.136986 a day, rounded up to $0.14 (Q-29).
        Assert.True(term.AnnualPercentageRate is > 5.1m and < 5.2m, $"APR {term.AnnualPercentageRate}");
        Assert.Equal(term.TotalOfPayments - term.AmountFinanced, term.FinanceCharge);

        // The loan still owes November's payment, so the first term stays current.
        var loan = await GetLoanAsync(loaded.LoanId);
        Assert.NotEqual(saved.PaymentTermId, loan.CurrentPaymentTermId);
        Assert.Equal(new DateOnly(2026, 11, 1), loan.NextPaymentDueDate);
    }

    [Fact]
    public async Task A_reduced_payment_plan_adds_its_steps_and_the_rest_in_one_save()
    {
        var loaded = await LoadLoanAsync(); // $1,000 at 5%, $100 from 2026-11-01; program minimum $50, at most 120 payments
        var user = await AddFullUserAsync(typeof(PaymentTerm), typeof(Loan));
        var steps = new List<PlanStep> { new(40m, 6, new(2027, 2, 1)), new(60m, 6, new(2027, 8, 1)) }; // $40 is under the minimum

        // On its own a term under the program minimum is still refused.
        var belowMinimum = await Assert.ThrowsAsync<ValidationException>(() => SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 40m, NumberOfPayments = 6, EffectiveDate = new(2026, 11, 4), FirstPaymentDueDate = new(2027, 2, 1),
        }));
        Assert.Contains("minimum", belowMinimum.Message);

        // Staff without Payment Term › Is Reduced Payment can't go under the program minimum; nobody can go under one month of interest ($4.17).
        var noBelow = await AddUserAsync([.. new[] { typeof(PaymentTerm), typeof(Loan) }.SelectMany(t => FieldCatalog.Find(t.Name)!.Fields)
            .Where(f => f.Field != nameof(PaymentTerm.IsReducedPayment)).Select(f => (f.Entity, f.Field, f.MaxAccess))]);
        var denied = await As(noBelow, sp => sp.GetRequiredService<PaymentTermService>().CheckPlanAsync(loaded.LoanId, steps));
        Assert.Contains("Only staff granted", Assert.Single(denied.Problems));
        var tooLow = await As(user, sp => sp.GetRequiredService<PaymentTermService>().CheckPlanAsync(loaded.LoanId, [new PlanStep(4m, 6, new(2027, 2, 1))]));
        Assert.Contains("one month of interest, $4.17", Assert.Single(tooLow.Problems));

        var check = await As(user, sp => sp.GetRequiredService<PaymentTermService>().CheckPlanAsync(loaded.LoanId, steps));
        Assert.True(check.PaysOff, string.Join("; ", check.Problems));
        // 3 payments of the original $100 (Nov–Jan) + 6 + 6 are counted, so the rest could have 120 − 15 = 105 payments;
        // it needs only a few, at the program minimum (what the level payment would be is under it).
        Assert.NotNull(check.Rest);
        var rest = check.Rest!;
        Assert.Equal((new DateOnly(2028, 2, 1), 50m), (rest.FirstDue, rest.Payment));
        Assert.InRange(rest.Count, 1, 10);

        var saved = await As(user, async sp =>
        {
            var terms = sp.GetRequiredService<PaymentTermService>();
            return await terms.SavePlanAsync(loaded.LoanId, steps, (await terms.GetAsync(loaded.LoanId))!.LoanRowVersion);
        });
        Assert.Equal(3, saved.PaymentTermIds.Count);
        var all = await fixture.AsUser(System, (_, db) => db.PaymentTerms.AsNoTracking().Where(t => t.LoanId == loaded.LoanId).OrderBy(t => t.PaymentTermId).ToListAsync());
        Assert.Equal([false, true, true, false], all.Select(t => t.IsReducedPayment)); // the original, two steps, the rest
        Assert.Equal([100m, 40m, 60m, 50m], all.Select(t => t.ExpectedPaymentAmount));
        Assert.All(all.Skip(1), t => Assert.Equal(DisclosureStatuses.Pending, t.DisclosureStatus));
        Assert.Equal(rest.Count, all[^1].NumberOfPayments);
        Assert.Equal(new DateOnly(2026, 11, 1), (await GetLoanAsync(loaded.LoanId)).NextPaymentDueDate); // November is still owed

        // The program's maximum is for the life of the loan: 3 already counted + 130 is too many.
        var tooMany = await As(user, sp =>
            sp.GetRequiredService<PaymentTermService>().CheckPlanAsync(loaded.LoanId, [new PlanStep(60m, 130, new(2027, 2, 1))]));
        Assert.Contains("life of the loan", Assert.Single(tooMany.Problems));
    }

    [Fact]
    public async Task A_new_term_on_another_day_moves_the_due_date_and_replaces_later_terms()
    {
        var loaded = await LoadLoanAsync(); // next due 2026-11-01, $100 × 12
        var user = await AddFullUserAsync(typeof(PaymentTerm), typeof(Loan));

        // From Nov 15: the Nov 1 payment is no longer on the schedule, so the due date moves to Nov 15.
        var moved = await SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 100m, NumberOfPayments = 11, EffectiveDate = new(2026, 11, 4), FirstPaymentDueDate = new(2026, 11, 15),
        });
        var loan = await GetLoanAsync(loaded.LoanId);
        Assert.Equal((new DateOnly(2026, 11, 15), (byte)15, (int?)moved.PaymentTermId), (loan.NextPaymentDueDate, loan.PaymentDueDay, loan.CurrentPaymentTermId));
        var terms = await As(user, sp => sp.GetRequiredService<PaymentTermService>().GetAsync(loaded.LoanId));
        Assert.Contains(terms!.Terms.Single(t => t.PaymentTermId != moved.PaymentTermId).PaymentTermId, terms.Replaced);

        // More than 2 months between steps is refused.
        var gap = await Assert.ThrowsAsync<ValidationException>(() => SaveTermAsync(user, new PaymentTerm
        {
            LoanId = loaded.LoanId, ExpectedPaymentAmount = 60m, NumberOfPayments = 24, EffectiveDate = new(2026, 11, 4), FirstPaymentDueDate = new(2028, 1, 15),
        }));
        Assert.Contains("more than 2 months", gap.Message);
    }

    [Fact]
    public async Task Identity_theft_status_and_dates_agree_and_the_decider_is_recorded()
    {
        var loaded = await LoadLoanAsync();
        var user = await AddFullUserAsync(typeof(Person), typeof(LoanParty));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        async Task Save(string status, DateOnly? claimed, DateOnly? decided) => await As(user, async sp =>
        {
            var people = sp.GetRequiredService<PersonService>();
            var p = (await people.GetAsync(loaded.BorrowerId))!;
            (p.IdentityTheftStatus, p.IdentityTheftClaimedDate, p.IdentityTheftDecidedDate) = (status, claimed, decided);
            await people.SaveAsync(p, SecretChange.None, SecretChange.None);
            return 0;
        });
        Task<Person> Get() => fixture.AsUser(System, (_, db) => db.People.AsNoTracking().SingleAsync(p => p.PersonId == loaded.BorrowerId));

        await Assert.ThrowsAsync<ValidationException>(() => Save(IdentityTheftStatuses.Claimed, null, null));             // no claimed date
        await Assert.ThrowsAsync<ValidationException>(() => Save(IdentityTheftStatuses.Claimed, today, today));          // undecided, yet a decided date
        await Assert.ThrowsAsync<ValidationException>(() => Save(IdentityTheftStatuses.Confirmed, today, today.AddDays(-1))); // decided before claimed
        await Assert.ThrowsAsync<ValidationException>(() => Save(IdentityTheftStatuses.None, today, null));              // no claim, yet a date

        await Save(IdentityTheftStatuses.Claimed, today.AddDays(-5), null);
        Assert.Null((await Get()).IdentityTheftDecidedByUserId);
        await Save(IdentityTheftStatuses.Confirmed, today.AddDays(-5), today);
        Assert.Equal((IdentityTheftStatuses.Confirmed, (int?)user), ((await Get()).IdentityTheftStatus, (await Get()).IdentityTheftDecidedByUserId));

        // Which loans it covers is ticked per loan, and shows on the loan's people.
        var party = Assert.Single(await As(user, sp => sp.GetRequiredService<PersonService>().LoansAsync(loaded.BorrowerId)));
        await As(user, async sp => { await sp.GetRequiredService<PersonService>().SaveIdentityTheftLoansAsync(loaded.BorrowerId, new Dictionary<int, bool> { [party.LoanPartyId] = true }); return 0; });
        var detail = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<LoanService>().GetAsync(loaded.LoanId));
        Assert.Equal(IdentityTheftStatuses.Confirmed, detail!.Parties.Single(p => p.PersonId == loaded.BorrowerId).IdentityTheft);

        // Only someone who may update the status can set it; the decider field itself can't be edited.
        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(Person), nameof(Person.IdentityTheftDecidedByUserId)));
    }

    [Fact]
    public async Task Notes_are_added_to_a_person_and_optionally_a_loan()
    {
        var loaded = await LoadLoanAsync();
        var writer = await AddUserAsync(
            (nameof(PersonNote), FieldCatalog.CreateField, AccessLevels.Update),
            (nameof(PersonNote), nameof(PersonNote.NoteText), AccessLevels.Inquiry));
        static PersonNoteService Notes(IServiceProvider sp) => sp.GetRequiredService<PersonNoteService>();

        await As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, null, "  Called borrower.\nLeft a voicemail.  "));
        await As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, loaded.LoanId, "Asked about the payoff."));

        // Newest first, trimmed, line breaks kept, written by the signed-in user.
        var forPerson = await As(writer, sp => Notes(sp).ForPersonAsync(loaded.BorrowerId));
        Assert.Equal(["Asked about the payoff.", "Called borrower.\nLeft a voicemail."], forPerson.Select(n => n.NoteText));
        Assert.All(forPerson, n => Assert.StartsWith("svc-", n.Author));
        Assert.Null(forPerson[1].LoanNumber);

        // Only the note tied to the loan shows on the loan.
        var forLoan = Assert.Single(await As(writer, sp => Notes(sp).ForLoanAsync(loaded.LoanId)));
        Assert.Equal("Asked about the payoff.", forLoan.NoteText);
        Assert.Equal(loaded.BorrowerId, forLoan.PersonId);
        Assert.NotNull(forLoan.LoanNumber);
    }

    [Fact]
    public async Task Notes_are_checked_and_can_never_be_changed_or_deleted()
    {
        var loaded = await LoadLoanAsync();
        var someoneElses = await LoadLoanAsync();
        var writer = await AddFullUserAsync(typeof(PersonNote));
        var reader = await AddUserAsync((nameof(PersonNote), nameof(PersonNote.NoteText), AccessLevels.Inquiry));
        var outsider = await AddUserAsync((nameof(Person), nameof(Person.LastName), AccessLevels.Inquiry));
        static PersonNoteService Notes(IServiceProvider sp) => sp.GetRequiredService<PersonNoteService>();

        await Assert.ThrowsAsync<ValidationException>(() => As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, null, "   ")));
        await Assert.ThrowsAsync<ValidationException>(() =>
            As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, null, new string('x', PersonNote.MaxLength + 1))));
        await Assert.ThrowsAsync<ValidationException>(() => As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, someoneElses.LoanId, "Wrong loan")));
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(reader, sp => Notes(sp).AddAsync(loaded.BorrowerId, null, "Not allowed")));
        await Assert.ThrowsAsync<FieldPermissionException>(() => As(outsider, sp => Notes(sp).ForPersonAsync(loaded.BorrowerId)));

        var noteId = await As(writer, sp => Notes(sp).AddAsync(loaded.BorrowerId, null, new string('x', PersonNote.MaxLength)));

        // Even the user with the most access allowed can't edit or delete a note (Q-66).
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(writer, async db =>
        {
            (await db.PersonNotes.SingleAsync(n => n.PersonNoteId == noteId)).NoteText = "Changed";
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(writer, async db =>
        {
            db.PersonNotes.Remove(await db.PersonNotes.SingleAsync(n => n.PersonNoteId == noteId));
            await db.SaveChangesAsync();
        }));
        var kept = Assert.Single(await As(reader, sp => Notes(sp).ForPersonAsync(loaded.BorrowerId)));
        Assert.Equal(PersonNote.MaxLength, kept.NoteText.Length);
    }
}
