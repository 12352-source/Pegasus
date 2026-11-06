using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.AccountAccess;
using Sls.Application.LoanLoad;
using Sls.Application.Servicing;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The Account Access API's service (Q-101): agency scoping, payoff figures, contact and ACH changes.</summary>
[Collection(DatabaseCollection.Name)]
public class AccountAccessTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static string NewSsn() => Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();

    private static readonly AchConsent GoodConsent = new()
    {
        AgreedAtUtc = DateTime.UtcNow.AddMinutes(-2), IpAddress = "203.0.113.7", AgreementVersion = "ACH-2026-11",
    };

    private sealed record Loaded(int LoanId, string LoanNumber, string SourceLoanId, string AccountNumber, int PersonId);

    /// <summary>A key for a new agency with the given switches, signed in as it would be by the API.</summary>
    private Task<AccountCaller> KeyAsync(string agency, ApiAccessChange access) => fixture.AsUser(System, async (sp, _) =>
    {
        var clients = sp.GetRequiredService<ApiClientService>();
        var name = "Access " + NewCode();
        var key = await clients.CreateAsync(name, agency);
        await clients.SetAccessAsync(name, access);
        return AccountCaller.From((await clients.AuthenticateAsync(key))!);
    });

    /// <summary>One loan for <paramref name="agency"/> (5% fixed, lender ACH discount 0.25%), with an email, address and phone.</summary>
    private async Task<Loaded> LoadLoanAsync(string agency)
    {
        var lenderCode = NewCode();
        var typeCode = NewCode();
        await fixture.AsUser(System, async db =>
        {
            var lender = new Lender { LenderCode = lenderCode, LenderName = "Access test", AchRateDiscount = 0.25m };
            db.AddRange(lender, new LoanProgram
            {
                LoanTypeCode = typeCode, LoanProgramName = "Access test", Lender = lender, MinimumPaymentAmount = 50m,
                MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, ZeroRateAllowed = true,
                DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            });
            await db.SaveChangesAsync();
        });
        var sourceId = "ACC-" + NewCode();
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var clients = sp.GetRequiredService<ApiClientService>();
            var key = await clients.CreateAsync("Loader " + NewCode(), agency);
            var client = await clients.AuthenticateAsync(key);
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "ACC",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode, LoanTypeCode = typeCode, LoanOpenDate = new(2026, 10, 1),
                        OriginalPrincipalAmount = 1000m, PrincipalBalance = 1000m, InterestStartDate = new(2026, 10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = 100m, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Alex", LastName = "Access" + NewCode()[..5], DateOfBirth = new(1999, 5, 6), Ssn = NewSsn(),
                            Email = "alex.old@example.com",
                            Addresses = [new() { Line1 = "1 First St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                            Phones = [new() { Number = "+15125550100", Type = PhoneTypes.Home }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        var item = result.Results.Single();
        Assert.Equal(LoanLoadStatuses.Loaded, item.Status);
        return await fixture.AsUser(System, async (_, db) =>
        {
            var loan = await db.Loans.AsNoTracking().SingleAsync(l => l.LoanNumber == item.LoanNumber);
            var person = await db.People.AsNoTracking().SingleAsync(p => p.AccountNumber == item.BorrowerAccountNumber);
            return new Loaded(loan.LoanId, loan.LoanNumber, sourceId, person.AccountNumber, person.PersonId);
        });
    }

    private Task<T> As<T>(int userId, Func<AccountAccessService, Task<T>> action) =>
        fixture.AsUser(userId, (sp, _) => action(sp.GetRequiredService<AccountAccessService>()));

    [Fact]
    public async Task A_loan_shows_payoff_rate_next_due_and_recent_payments_to_its_own_agency_only()
    {
        var agency = "A" + NewCode()[..8];
        var loaded = await LoadLoanAsync(agency);
        var viewer = await KeyAsync(agency, new(ViewAccounts: true));

        // A payment, so there's one to list. Posted as SYSTEM, which may post anything.
        await fixture.AsUser(System, async (sp, db) =>
        {
            var rowVersion = (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loaded.LoanId)).RowVersion;
            return await sp.GetRequiredService<PaymentService>().PostAsync(loaded.LoanId, rowVersion, 25m, new DateOnly(2026, 10, 20), PaymentSources.Check);
        });

        var view = (await As(System, s => s.GetLoanAsync(viewer, loaded.LoanNumber)))!;
        Assert.Equal((loaded.SourceLoanId, 5m, "PAPER", 100m), (view.SourceLoanId, view.InterestRate, view.PaymentMethod, view.ScheduledPaymentAmount));
        Assert.Equal(view.PrincipalBalance + view.InterestOwed + view.LateFeesOwed, view.PayoffAmount);
        Assert.Equal(InterestMath.DailyInterest(view.PrincipalBalance, 5m, view.AsOfDate), view.DailyInterest);
        Assert.Equal((25m, false), (view.RecentPayments.Single().TotalAmount, view.RecentPayments.Single().IsReversed));
        Assert.Equal((loaded.AccountNumber, PartyRoles.Borrower), (view.People.Single().AccountNumber, view.People.Single().Role));

        // Found by the agency's own ID too.
        Assert.Equal(loaded.LoanNumber, (await As(System, s => s.GetLoanBySourceIdAsync(viewer, loaded.SourceLoanId)))!.LoanNumber);

        // Another agency's key sees nothing, not even that the loan or person exists.
        var stranger = await KeyAsync("Z" + NewCode()[..8], new(ViewAccounts: true));
        Assert.Null(await As(System, s => s.GetLoanAsync(stranger, loaded.LoanNumber)));
        Assert.Null(await As(System, s => s.GetPersonAsync(stranger, loaded.AccountNumber)));

        // A key without the view switch is refused.
        var loader = await KeyAsync(agency, new());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => As(System, s => s.GetLoanAsync(loader, loaded.LoanNumber)));
    }

    [Fact]
    public async Task Contact_changes_save_at_once_as_the_key_user_and_queue_a_notice_to_the_old_email()
    {
        var agency = "C" + NewCode()[..8];
        var loaded = await LoadLoanAsync(agency);
        var portal = await KeyAsync(agency, new(ViewAccounts: true, UpdateContact: true));
        var keyUser = portal.AppUserId!.Value;

        // Mail came back from the old address.
        await fixture.AsUser(System, async db =>
        {
            var address = await db.PersonAddresses.SingleAsync(a => a.PersonId == loaded.PersonId);
            address.ReturnedMailCode = ReturnedMailCodes.Returned;
            await db.SaveChangesAsync();
        });

        var view = (await As(keyUser, s => s.UpdateContactAsync(portal, loaded.AccountNumber, new ContactUpdateRequest
        {
            Email = "alex.new@example.com",
            MailingAddress = new() { Line1 = "9 Ninth Ave", City = "Dallas", StateProvince = "TX", PostalCode = "75201" },
            Phones = [new() { Number = "+15125550199", Type = PhoneTypes.Mobile }, new() { Number = "+15125550100", Type = PhoneTypes.Home }],
        })))!;

        Assert.Equal("alex.new@example.com", view.Email);
        Assert.Equal(("9 Ninth Ave", "Dallas", ReturnedMailCodes.None), (view.MailingAddress!.Line1, view.MailingAddress.City, view.MailingAddress.ReturnedMail));
        Assert.Equal(["+15125550199", "+15125550100"], view.Phones.Select(p => p.Number));
        Assert.True(view.Phones[0].IsPrimary);

        await fixture.AsUser(System, async db =>
        {
            var notice = await db.EmailChangeNotices.AsNoTracking().SingleAsync(n => n.PersonId == loaded.PersonId);
            Assert.Equal(("alex.old@example.com", (DateTime?)null, portal.ApiClientId), (notice.SendTo, notice.SentAtUtc, notice.ApiClientId));
            // The audit history names the key's user, with the old email.
            var audit = await db.AuditLogs.AsNoTracking()
                .SingleAsync(a => a.TableName == "People" && a.RecordKey == loaded.PersonId.ToString() && a.FieldName == nameof(Person.Email) && a.Action == AuditActions.Update);
            Assert.Equal((keyUser, "alex.old@example.com"), (audit.UserId, audit.OldValue));
            Assert.Equal(keyUser, (await db.People.AsNoTracking().SingleAsync(p => p.PersonId == loaded.PersonId)).UpdatedByUserId);
        });

        // Bad values are refused field by field, and nothing changes.
        var refused = await Assert.ThrowsAsync<AccountRequestException>(() => As(keyUser, s => s.UpdateContactAsync(portal, loaded.AccountNumber,
            new ContactUpdateRequest { Email = "", Phones = [new() { Number = "5125550100" }] })));
        Assert.Equal(["email", "phones[0].number"], refused.Errors.Select(e => e.Field));

        // Never as SYSTEM, which would skip the permission check; never without the switch.
        await Assert.ThrowsAsync<InvalidOperationException>(() => As(System, s => s.UpdateContactAsync(portal, loaded.AccountNumber,
            new ContactUpdateRequest { Email = "x@example.com" })));
        var viewer = await KeyAsync(agency, new(ViewAccounts: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => As(keyUser, s => s.UpdateContactAsync(viewer, loaded.AccountNumber,
            new ContactUpdateRequest { Email = "x@example.com" })));
    }

    [Fact]
    public async Task Ach_sign_up_records_web_consent_and_stopping_puts_the_discount_back()
    {
        var agency = "H" + NewCode()[..8];
        var loaded = await LoadLoanAsync(agency);
        var portal = await KeyAsync(agency, new(UpdateAch: true));
        var keyUser = portal.AppUserId!.Value;

        var onAch = (await As(keyUser, s => s.SignUpAchAsync(portal, loaded.LoanNumber,
            new AchSignUpRequest { RoutingNumber = "021000021", AccountNumber = "123456789012", Consent = GoodConsent })))!;
        Assert.Equal(("ACH", 4.75m, "021000021", "•••• 9012"), (onAch.PaymentMethod, onAch.InterestRate, onAch.AchRoutingNumber, onAch.AchAccount));

        // A new bank account doesn't take the discount off twice.
        var changed = (await As(keyUser, s => s.SignUpAchAsync(portal, loaded.LoanNumber,
            new AchSignUpRequest { RoutingNumber = "011000015", AccountNumber = "999988887777", Consent = GoodConsent })))!;
        Assert.Equal((4.75m, "•••• 7777"), (changed.InterestRate, changed.AchAccount));

        var off = (await As(keyUser, s => s.StopAchAsync(portal, loaded.LoanNumber,
            new AchStopRequest { Consent = new() { AgreedAtUtc = DateTime.UtcNow, IpAddress = "2001:db8::1" } })))!;
        Assert.Equal(("PAPER", 5m, (string?)null), (off.PaymentMethod, off.InterestRate, off.AchAccount));

        await fixture.AsUser(System, async db =>
        {
            var consents = await db.LoanAchAuthorizations.AsNoTracking().Where(a => a.LoanId == loaded.LoanId).OrderBy(a => a.LoanAchAuthorizationId).ToListAsync();
            Assert.Equal([AchAuthorizationActions.SignUp, AchAuthorizationActions.Change, AchAuthorizationActions.Stop], consents.Select(c => c.Action));
            Assert.All(consents, c => Assert.Equal((AchEntryClasses.Web, keyUser), (c.EntryClass, c.CreatedByUserId)));
            Assert.Equal(("203.0.113.7", "ACH-2026-11", "9012"), (consents[0].IpAddress, consents[0].AgreementVersion, consents[0].AccountLast4));
            Assert.Equal(keyUser, (await db.Loans.AsNoTracking().SingleAsync(l => l.LoanId == loaded.LoanId)).UpdatedByUserId);
        });

        // Consent is required; stopping a loan that isn't on ACH is refused.
        var refused = await Assert.ThrowsAsync<AccountRequestException>(() => As(keyUser, s => s.SignUpAchAsync(portal, loaded.LoanNumber,
            new AchSignUpRequest { RoutingNumber = "021000021", AccountNumber = "123456789012",
                Consent = new() { AgreedAtUtc = DateTime.UtcNow.AddDays(1), IpAddress = "not an ip" } })));
        Assert.Equal(["consent.agreedAtUtc", "consent.ipAddress", "consent.agreementVersion"], refused.Errors.Select(e => e.Field));
        await Assert.ThrowsAsync<AccountRequestException>(() => As(keyUser, s => s.StopAchAsync(portal, loaded.LoanNumber,
            new AchStopRequest { Consent = GoodConsent })));

        // Another agency's key can't touch it.
        var stranger = await KeyAsync("Z" + NewCode()[..8], new(UpdateAch: true));
        Assert.Null(await As(stranger.AppUserId!.Value, s => s.SignUpAchAsync(stranger, loaded.LoanNumber,
            new AchSignUpRequest { RoutingNumber = "021000021", AccountNumber = "123456789012", Consent = GoodConsent })));
    }

    [Fact]
    public async Task Each_key_gets_an_inactive_user_of_its_own_and_old_keys_keep_loading_loans()
    {
        var caller = await KeyAsync("U" + NewCode()[..8], new());
        await fixture.AsUser(System, async db =>
        {
            var client = await db.ApiClients.AsNoTracking().Include(c => c.AppUser).SingleAsync(c => c.ApiClientId == caller.ApiClientId);
            Assert.True(client.CanLoadLoans);
            Assert.False(client.CanViewAccounts || client.CanUpdateContact || client.CanUpdateAch);
            Assert.Equal((ApiClientService.UserLoginPrefix + client.ApiClientId, false), (client.AppUser!.AdLogin, client.AppUser.IsActive));
        });
    }

    [Fact]
    public async Task On_the_website_only_an_administrator_can_add_and_switch_keys_and_key_users_stay_off_the_users_page()
    {
        var (adminId, clerkId) = await fixture.AsUser(System, async (_, db) =>
        {
            var admin = new AppUser { AdLogin = "admin-" + NewCode(), DisplayName = "Admin", IsAdmin = true };
            var clerk = new AppUser { AdLogin = "clerk-" + NewCode(), DisplayName = "Clerk" };
            db.AddRange(admin, clerk);
            await db.SaveChangesAsync();
            return (admin.UserId, clerk.UserId);
        });
        var name = "Page " + NewCode();

        var saved = await fixture.AsUser(adminId, async (sp, _) =>
        {
            var clients = sp.GetRequiredService<ApiClientService>();
            await clients.CreateAsync(name, "PAGE");
            return await clients.SetAccessAsync(name, new ApiAccessChange(true, true, true, false));
        });
        Assert.Equal((true, true, true, false), (saved.CanLoadLoans, saved.CanViewAccounts, saved.CanUpdateContact, saved.CanUpdateAch));
        Assert.NotNull(saved.AppUserId);

        await Assert.ThrowsAsync<Sls.Application.Security.FieldPermissionException>(() => fixture.AsUser(clerkId, (sp, _) =>
            sp.GetRequiredService<ApiClientService>().SetAccessAsync(name, new ApiAccessChange(UpdateAch: true))));

        var users = await fixture.AsUser(adminId, (sp, _) => sp.GetRequiredService<Sls.Application.Security.UserAdminService>().ListUsersAsync());
        Assert.DoesNotContain(users, u => u.UserId == saved.AppUserId);
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.AsUser(adminId, (sp, _) =>
            sp.GetRequiredService<Sls.Application.Security.UserAdminService>().AddUserAsync("API:999", "Sneaky", isAdmin: true)));
    }

    [Theory]
    [InlineData(IdentityTheftStatuses.Claimed, true)]
    [InlineData(IdentityTheftStatuses.Confirmed, true)]
    [InlineData(IdentityTheftStatuses.NotUpheld, false)]
    public async Task An_identity_theft_claim_stops_every_change_through_the_api_but_not_reading(string status, bool held)
    {
        var agency = "T" + NewCode()[..8];
        var loaded = await LoadLoanAsync(agency);
        var portal = await KeyAsync(agency, new(ViewAccounts: true, UpdateContact: true, UpdateAch: true));
        var keyUser = portal.AppUserId!.Value;
        await fixture.AsUser(System, async db =>
        {
            var person = await db.People.SingleAsync(p => p.PersonId == loaded.PersonId);
            person.IdentityTheftStatus = status;
            person.IdentityTheftClaimedDate = new DateOnly(2026, 11, 1);
            await db.SaveChangesAsync();
        });

        Task Contact() => As(keyUser, s => s.UpdateContactAsync(portal, loaded.AccountNumber, new ContactUpdateRequest { Email = "thief@example.com" }));
        Task Ach() => As(keyUser, s => s.SignUpAchAsync(portal, loaded.LoanNumber,
            new AchSignUpRequest { RoutingNumber = "021000021", AccountNumber = "123456789012", Consent = GoodConsent }));

        if (held)
        {
            // The reply doesn't say why, so the claim stays private.
            foreach (var change in new[] { Contact, Ach })
                Assert.Equal(AccountAccessService.OnHoldMessage, (await Assert.ThrowsAsync<AccountRequestException>(change)).Errors.Single().Message);
            var person = await fixture.AsUser(System, (_, db) => db.People.AsNoTracking().SingleAsync(p => p.PersonId == loaded.PersonId));
            Assert.Equal("alex.old@example.com", person.Email);
            Assert.Equal("PAPER", (await As(System, s => s.GetLoanAsync(portal, loaded.LoanNumber)))!.PaymentMethod);
        }
        else
        {
            await Contact();
            await Ach();
        }
    }
}
