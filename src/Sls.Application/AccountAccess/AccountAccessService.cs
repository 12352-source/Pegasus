using System.Linq.Expressions;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Application.Servicing;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.AccountAccess;

/// <summary>
/// What a borrower portal or the agency's own system may see and change through the API (Q-101, R-49 – R-53):
/// loans and payoff (view only), a person's contact details, and ACH with the borrower's online consent.
///
/// A caller only ever reaches loans its own agency sent (Loan.SourceAgencyCode), and the people on them. Anything
/// else is "not found", so a caller can't learn what other agencies have on file. Changes are saved as the API
/// key's own user, so the audit history names the caller. That user has no permissions of its own; each change
/// allows exactly the fields it touches, and PermissionGuard still refuses anything else in the save.
/// The API must make <see cref="ICurrentUser"/> that user before calling an update.
/// </summary>
public class AccountAccessService(
    IDbContextFactory<SlsDbContext> dbFactory, ICurrentUser currentUser, SaveAllowances allowances, ISensitiveDataProtector protector,
    BusinessClock business, TimeProvider clock)
{
    public const int RecentPaymentCount = 10;
    public const int MaxPhones = 3;
    /// <summary>How far ahead of our clock a consent time may be, for a caller whose clock runs a little fast.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private static readonly FieldKey[] ContactFields =
    [
        new(nameof(Person), nameof(Person.Email)),
        .. new[]
        {
            FieldCatalog.CreateField, nameof(PersonAddress.AddressType), nameof(PersonAddress.CountryCode), nameof(PersonAddress.AddressLine1),
            nameof(PersonAddress.AddressLine2), nameof(PersonAddress.AddressLine3), nameof(PersonAddress.City), nameof(PersonAddress.StateProvince),
            nameof(PersonAddress.PostalCode), nameof(PersonAddress.ReturnedMailCode), nameof(PersonAddress.ReturnedMailDate), nameof(PersonAddress.IsPrimary),
        }.Select(f => new FieldKey(nameof(PersonAddress), f)),
        .. new[]
        {
            FieldCatalog.CreateField, FieldCatalog.DeleteField, nameof(PersonPhone.PhoneNumber), nameof(PersonPhone.PhoneType), nameof(PersonPhone.IsPrimary),
        }.Select(f => new FieldKey(nameof(PersonPhone), f)),
        new(nameof(EmailChangeNotice), FieldCatalog.CreateField),
    ];

    private static readonly FieldKey[] AchFields =
    [
        .. LoanAch.GroupCopiedFields, // payment method, bank details and the rate discount
        new(nameof(LoanAchAuthorization), FieldCatalog.CreateField),
    ];

    // ---- Reading -----------------------------------------------------------------------------------------------

    /// <summary>A loan by Pegasus loan number, or null if there's none the caller's agency sent.</summary>
    public Task<LoanAccountView?> GetLoanAsync(AccountCaller caller, string loanNumber, CancellationToken ct = default)
    {
        var number = loanNumber.Trim();
        return LoanViewAsync(caller, l => l.LoanNumber == number, ct);
    }

    /// <summary>A loan by the agency's own loan ID (the sourceLoanId it was loaded with), or null.</summary>
    public Task<LoanAccountView?> GetLoanBySourceIdAsync(AccountCaller caller, string sourceLoanId, CancellationToken ct = default)
    {
        var id = sourceLoanId.Trim();
        return LoanViewAsync(caller, l => l.SourceLoanId == id, ct);
    }

    /// <summary>A person by account number, or null unless they're on one of the caller's agency's loans.</summary>
    public async Task<PersonContactView?> GetPersonAsync(AccountCaller caller, string accountNumber, CancellationToken ct = default)
    {
        Require(caller.CanViewAccounts || caller.CanUpdateContact, "view accounts");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var personId = await VisiblePersonIdAsync(db, caller, accountNumber, ct);
        return personId is null ? null : await PersonViewAsync(db, caller, personId.Value, ct);
    }

    private async Task<LoanAccountView?> LoanViewAsync(AccountCaller caller, Expression<Func<Loan, bool>> match, CancellationToken ct)
    {
        Require(caller.CanViewAccounts || caller.CanUpdateAch, "view accounts");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var loanId = await db.Loans.AsNoTracking().Where(l => l.SourceAgencyCode == caller.AgencyCode).Where(match)
            .Select(l => (int?)l.LoanId).SingleOrDefaultAsync(ct);
        return loanId is null ? null : await LoanViewAsync(db, loanId.Value, ct);
    }

    /// <summary>
    /// Today's figures, worked out the way a payment posted today would see them. The ledger brings interest
    /// forward on the tracked loan, so this context must never be saved.
    /// </summary>
    private async Task<LoanAccountView> LoanViewAsync(SlsDbContext db, int loanId, CancellationToken ct)
    {
        var today = business.Today;
        var ledger = await LoanLedger.LoadAsync(db, loanId, today, ct) ?? throw new InvalidOperationException("The loan has gone.");
        var payoff = ledger.PayoffOn(today);
        var loan = ledger.Loan;
        var lenderCode = await db.Lenders.AsNoTracking().Where(x => x.LenderId == loan.LenderId).Select(x => x.LenderCode).SingleAsync(ct);
        var people = await db.LoanParties.AsNoTracking().Where(p => p.LoanId == loanId)
            .OrderBy(p => p.Role == PartyRoles.Borrower ? 0 : p.Role == PartyRoles.Cosigner ? 1 : 2).ThenBy(p => p.Sequence)
            .Select(p => new LoanPartyView(p.Person.AccountNumber, p.Role, p.Sequence, p.Person.FirstName, p.Person.LastName)).ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(p => p.LoanId == loanId)
            .OrderByDescending(p => p.EffectiveDate).ThenByDescending(p => p.PaymentId).Take(RecentPaymentCount)
            .Select(p => new PaymentView(p.EffectiveDate, p.TotalAmount, p.PrincipalAmount, p.InterestAmount, p.LateFeeAmount, p.PaymentSource, p.IsReversed))
            .ToListAsync(ct);
        var onAch = loan.PaymentMethod == PaymentMethods.Ach;

        return new LoanAccountView(
            loan.LoanNumber, loan.SourceLoanId, loan.SourceAccountNumber, lenderCode, loan.LoanTypeCode, loan.LoanStatus,
            loan.LoanOpenDate, loan.OriginalPrincipalAmount, today,
            loan.RateType, ledger.RateOn(today), loan.PrincipalBalance, Math.Max(0m, InterestMath.ToCents(loan.InterestAccrued)),
            loan.LateFeeAssessed - loan.LateFeePaid - loan.LateFeeWaived, payoff, ledger.DailyInterestOn(today),
            loan.NextPaymentDueDate, ledger.ScheduledPayment, loan.DaysPastDue, loan.AmountPastDue, loan.DateLastPaid,
            onAch ? "ACH" : "PAPER", onAch ? loan.AchRoutingNumber : null,
            onAch && loan.AchAccountNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null,
            await BillingGroupService.SharesGroupAsync(db, loan, ct), people, payments);
    }

    private static async Task<PersonContactView> PersonViewAsync(SlsDbContext db, AccountCaller caller, int personId, CancellationToken ct)
    {
        var person = await db.People.AsNoTracking().Include(p => p.Addresses).Include(p => p.Phones).AsSplitQuery()
            .SingleAsync(p => p.PersonId == personId, ct);
        var loans = await db.LoanParties.AsNoTracking()
            .Where(p => p.PersonId == personId && p.Loan.SourceAgencyCode == caller.AgencyCode)
            .OrderBy(p => p.Loan.LoanNumber)
            .Select(p => new PersonLoanView(p.Loan.LoanNumber, p.Loan.SourceLoanId, p.Role, p.Loan.LoanStatus)).ToListAsync(ct);
        var address = person.Addresses.FirstOrDefault(a => a.IsPrimary);
        return new PersonContactView(person.AccountNumber, person.FirstName, person.MiddleInitial, person.LastName, person.Email,
            address is null ? null : new AddressView(address.AddressType, address.CountryCode, address.AddressLine1, address.AddressLine2,
                address.AddressLine3, address.City, address.StateProvince, address.PostalCode, address.ReturnedMailCode),
            person.Phones.OrderByDescending(p => p.IsPrimary).ThenBy(p => p.PersonPhoneId)
                .Select(p => new PhoneView(p.PhoneNumber, p.PhoneType, p.IsPrimary)).ToList(),
            loans);
    }

    private static Task<int?> VisiblePersonIdAsync(SlsDbContext db, AccountCaller caller, string accountNumber, CancellationToken ct)
    {
        var number = accountNumber.Trim();
        return db.People.AsNoTracking()
            .Where(p => p.AccountNumber == number && p.LoanParties.Any(lp => lp.Loan.SourceAgencyCode == caller.AgencyCode))
            .Select(p => (int?)p.PersonId).SingleOrDefaultAsync(ct);
    }

    // ---- Contact details ---------------------------------------------------------------------------------------

    /// <summary>
    /// Changes a person's email, primary address and/or phones (Q-101: saved at once). A changed email also queues
    /// a notice to the old address. Returns null if the person isn't on one of the caller's agency's loans.
    /// </summary>
    public async Task<PersonContactView?> UpdateContactAsync(AccountCaller caller, string accountNumber, ContactUpdateRequest? request,
        CancellationToken ct = default)
    {
        Require(caller.CanUpdateContact, "update contact details");
        RequireActingAs(caller);
        var errors = CheckContact(request);
        if (errors.Count > 0) throw new AccountRequestException(errors);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await VisiblePersonIdAsync(db, caller, accountNumber, ct) is not { } personId) return null;
        var person = await db.People.Include(p => p.Addresses).Include(p => p.Phones).AsSplitQuery().SingleAsync(p => p.PersonId == personId, ct);
        if (IdentityTheftStatuses.IsActive(person.IdentityTheftStatus)) throw OnHold();

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            using (allowances.Allow(ContactFields))
            {
                if (Clean(request!.Email) is { } email && !string.Equals(email, person.Email, StringComparison.OrdinalIgnoreCase))
                {
                    if (person.Email is { } old)
                        db.EmailChangeNotices.Add(new EmailChangeNotice { PersonId = personId, ApiClientId = caller.ApiClientId, SendTo = old });
                    person.Email = email;
                }

                if (request.MailingAddress is { } a) ReplacePrimaryAddress(db, person, a);

                if (request.Phones is { } phones)
                {
                    // One primary per person, checked row by row: unmark the kept ones and remove the others first.
                    var numbers = phones.Select(p => p.Number!.Trim()).ToList();
                    foreach (var old in person.Phones.ToList())
                    {
                        if (numbers.Contains(old.PhoneNumber)) old.IsPrimary = false;
                        else
                        {
                            db.PersonPhones.Remove(old);
                            person.Phones.Remove(old);
                        }
                    }
                    await db.SaveChangesAsync(ct);
                    for (var i = 0; i < phones.Count; i++)
                    {
                        var row = person.Phones.FirstOrDefault(p => p.PhoneNumber == numbers[i]);
                        if (row is null) person.Phones.Add(row = new PersonPhone { PersonId = personId, PhoneNumber = numbers[i] });
                        row.PhoneType = Clean(phones[i].Type) ?? PhoneTypes.Mobile;
                        row.IsPrimary = i == 0;
                    }
                }
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        return await PersonViewAsync(db, caller, personId, ct);
    }

    /// <summary>Updates the primary address in place (its old values stay in the audit history), or adds one.</summary>
    private static void ReplacePrimaryAddress(SlsDbContext db, Person person, AddressDetails a)
    {
        var row = person.Addresses.FirstOrDefault(x => x.IsPrimary);
        if (row is null) db.PersonAddresses.Add(row = new PersonAddress { PersonId = person.PersonId, IsPrimary = true });
        var before = (row.AddressType, row.CountryCode, row.AddressLine1, row.AddressLine2, row.AddressLine3, row.City, row.StateProvince, row.PostalCode);
        row.AddressType = Clean(a.Type) ?? AddressTypes.Mailing;
        row.CountryCode = Clean(a.CountryCode) ?? "US";
        row.AddressLine1 = a.Line1!.Trim();
        row.AddressLine2 = Clean(a.Line2);
        row.AddressLine3 = Clean(a.Line3);
        row.City = a.City!.Trim();
        row.StateProvince = Clean(a.StateProvince);
        row.PostalCode = Clean(a.PostalCode);
        // Mail hasn't come back from a different address yet.
        if (before != (row.AddressType, row.CountryCode, row.AddressLine1, row.AddressLine2, row.AddressLine3, row.City, row.StateProvince, row.PostalCode))
        {
            row.ReturnedMailCode = ReturnedMailCodes.None;
            row.ReturnedMailDate = null;
        }
    }

    internal static List<LoadError> CheckContact(ContactUpdateRequest? request)
    {
        if (request is null) return [new("", "the request body is empty")];
        if (request.Email is null && request.MailingAddress is null && request.Phones is null)
            return [new("", "send at least one of email, mailingAddress or phones")];

        var errors = new List<LoadError>();
        if (request.Email is not null)
        {
            var email = request.Email.Trim();
            if (email.Length == 0) errors.Add(new("email", "can't be removed; leave it out to keep the current one"));
            else if (email.Length > 254) errors.Add(new("email", "can be at most 254 characters"));
            else if (!ContactRules.IsEmail(email)) errors.Add(new("email", "isn't a valid email address"));
        }

        if (request.MailingAddress is { } a)
        {
            const string p = "mailingAddress";
            if (Clean(a.Type) is { } type && !AddressTypes.All.Contains(type)) errors.Add(new($"{p}.type", $"must be one of {string.Join(", ", AddressTypes.All)}"));
            var country = Clean(a.CountryCode) ?? "US";
            if (country.Length != 2 || !country.All(char.IsAsciiLetterUpper)) errors.Add(new($"{p}.countryCode", "must be 2 capital letters, e.g. US"));
            Text(a.Line1, $"{p}.line1", 100, required: true);
            Text(a.Line2, $"{p}.line2", 100);
            Text(a.Line3, $"{p}.line3", 100);
            Text(a.City, $"{p}.city", 60, required: true);
            if (country == "US")
            {
                if (!ContactRules.UsStates.Contains(Clean(a.StateProvince) ?? "")) errors.Add(new($"{p}.stateProvince", "must be a 2-letter US state code"));
                if (!ContactRules.IsUsZip(Clean(a.PostalCode))) errors.Add(new($"{p}.postalCode", "must be a ZIP code: 12345 or 12345-6789"));
            }
            else
            {
                Text(a.StateProvince, $"{p}.stateProvince", 60);
                Text(a.PostalCode, $"{p}.postalCode", 20);
            }
        }

        if (request.Phones is { } phones)
        {
            if (phones.Count is 0 or > MaxPhones) errors.Add(new("phones", $"must list 1 to {MaxPhones} phones; the first is the primary one"));
            for (var i = 0; i < phones.Count; i++)
            {
                var path = $"phones[{i}]";
                if (phones[i] is not { } ph) { errors.Add(new(path, "is empty")); continue; }
                if (!ContactRules.IsPhoneNumber(ph.Number?.Trim())) errors.Add(new($"{path}.number", "must be in international form, e.g. +15125550100"));
                if (Clean(ph.Type) is { } type && !PhoneTypes.All.Contains(type)) errors.Add(new($"{path}.type", $"must be one of {string.Join(", ", PhoneTypes.All)}"));
            }
            if (phones.Where(p => p?.Number is not null).GroupBy(p => p!.Number!.Trim()).Any(g => g.Count() > 1))
                errors.Add(new("phones", "lists the same number twice"));
        }
        return errors;

        void Text(string? value, string field, int max, bool required = false)
        {
            var text = Clean(value);
            if (text is null) { if (required) errors.Add(new(field, "is required")); }
            else if (text.Length > max) errors.Add(new(field, $"can be at most {max} characters"));
        }
    }

    // ---- ACH ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts the loan on ACH, or replaces its bank account (Q-13: the lender's discount comes off the rate the first
    /// time), and records the borrower's consent. Returns null if the caller's agency didn't send the loan.
    /// </summary>
    public async Task<LoanAccountView?> SignUpAchAsync(AccountCaller caller, string loanNumber, AchSignUpRequest? request, CancellationToken ct = default)
    {
        Require(caller.CanUpdateAch, "change ACH");
        RequireActingAs(caller);
        if (request is null) throw new AccountRequestException([new("", "the request body is empty")]);
        var errors = new List<LoadError>();
        var routing = request.RoutingNumber?.Trim();
        var account = request.AccountNumber?.Trim();
        if (!BankNumbers.IsValidRoutingNumber(routing)) errors.Add(new("routingNumber", "isn't a valid 9-digit ABA routing number"));
        if (!BankNumbers.IsValidAccountNumber(account)) errors.Add(new("accountNumber", "must be 4 to 17 digits"));
        var accountType = request.AccountType?.Trim().ToLowerInvariant() switch
        {
            null or "" or "checking" => BankAccountTypes.Checking,
            "savings" => BankAccountTypes.Savings,
            _ => null,
        };
        if (accountType is null) errors.Add(new("accountType", "must be \"checking\" or \"savings\""));
        CheckConsent(request.Consent, versionRequired: true, errors);
        if (errors.Count > 0) throw new AccountRequestException(errors);

        return await ChangeAchAsync(caller, loanNumber, async (db, loan) =>
        {
            var action = loan.PaymentMethod == PaymentMethods.Ach ? AchAuthorizationActions.Change : AchAuthorizationActions.SignUp;
            var discount = await db.Lenders.Where(l => l.LenderId == loan.LenderId).Select(l => l.AchRateDiscount).SingleAsync(ct);
            LoanAch.SignUp(db, business.Today, loan, discount, routing!, protector.Protect(account!), accountType!);
            // Only the last 4 digits, and none of a short number (the same rule as masking).
            return Consent(caller, loan, action, request.Consent!, routing, account!.Length >= 8 ? account[^4..] : null);
        }, ct);
    }

    /// <summary>Takes the loan off ACH (paper bills, the discount put back) and records the borrower's request.</summary>
    public async Task<LoanAccountView?> StopAchAsync(AccountCaller caller, string loanNumber, AchStopRequest? request, CancellationToken ct = default)
    {
        Require(caller.CanUpdateAch, "change ACH");
        RequireActingAs(caller);
        if (request is null) throw new AccountRequestException([new("", "the request body is empty")]);
        var errors = new List<LoadError>();
        CheckConsent(request.Consent, versionRequired: false, errors);
        if (errors.Count > 0) throw new AccountRequestException(errors);

        return await ChangeAchAsync(caller, loanNumber, (db, loan) =>
        {
            if (loan.PaymentMethod != PaymentMethods.Ach) throw new AccountRequestException([new("", "this loan isn't on ACH")]);
            LoanAch.Leave(db, business.Today, loan);
            return Task.FromResult(Consent(caller, loan, AchAuthorizationActions.Stop, request.Consent!, null, null));
        }, ct);
    }

    private async Task<LoanAccountView?> ChangeAchAsync(AccountCaller caller, string loanNumber,
        Func<SlsDbContext, Loan, Task<LoanAchAuthorization>> change, CancellationToken ct)
    {
        int loanId;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var number = loanNumber.Trim();
            var loan = await db.Loans.SingleOrDefaultAsync(l => l.LoanNumber == number && l.SourceAgencyCode == caller.AgencyCode, ct);
            if (loan is null) return null;
            if (loan.LoanStatus != LoanStatuses.Active)
                throw new AccountRequestException([new("", $"this loan is {loan.LoanStatus}; only active loans can change ACH")]);
            // Q-96: a loan billed with the borrower's other loans pays the group's way; staff change the group's ACH on the Billing Groups page.
            // A loan alone in its group (Q-106) changes its own, and the group follows.
            if (await BillingGroupService.SharesGroupAsync(db, loan, ct))
                throw new AccountRequestException([new("", "this loan is billed together with the borrower's other loans; staff change ACH for the whole group")]);
            // Q-102: anyone on the loan with an open or confirmed identity theft claim, whichever loans the claim covers.
            var claimed = IdentityTheftStatuses.Claimed;
            var confirmed = IdentityTheftStatuses.Confirmed;
            if (await db.LoanParties.AnyAsync(p => p.LoanId == loan.LoanId
                    && (p.Person.IdentityTheftStatus == claimed || p.Person.IdentityTheftStatus == confirmed), ct))
                throw OnHold();

            db.LoanAchAuthorizations.Add(await change(db, loan));
            await BillingGroupService.SyncSoloGroupAsync(db, loan, ct);
            using (allowances.Allow([.. AchFields, .. BillingGroupService.SoloGroupFields]))
                await db.SaveChangesAsync(ct);
            loanId = loan.LoanId;
        }
        await using var fresh = await dbFactory.CreateDbContextAsync(ct);
        return await LoanViewAsync(fresh, loanId, ct);
    }

    private static LoanAchAuthorization Consent(AccountCaller caller, Loan loan, string action, AchConsent consent, string? routing, string? last4) => new()
    {
        LoanId = loan.LoanId, ApiClientId = caller.ApiClientId, Action = action, EntryClass = AchEntryClasses.Web,
        AuthorizedAtUtc = consent.AgreedAtUtc!.Value.ToUniversalTime(),
        IpAddress = IPAddress.Parse(consent.IpAddress!.Trim()).ToString(), AgreementVersion = Clean(consent.AgreementVersion),
        RoutingNumber = routing, AccountLast4 = last4,
    };

    private void CheckConsent(AchConsent? consent, bool versionRequired, List<LoadError> errors)
    {
        if (consent is null) { errors.Add(new("consent", "is required: when and from where the borrower agreed")); return; }
        if (consent.AgreedAtUtc is not { } at) errors.Add(new("consent.agreedAtUtc", "is required, in UTC, e.g. 2026-11-06T15:04:05Z"));
        else if (at.ToUniversalTime() > clock.GetUtcNow().UtcDateTime + ClockSkew) errors.Add(new("consent.agreedAtUtc", "can't be in the future"));
        if (!IPAddress.TryParse(consent.IpAddress?.Trim() ?? "", out _)) errors.Add(new("consent.ipAddress", "must be the borrower's IPv4 or IPv6 address"));
        var version = Clean(consent.AgreementVersion);
        if (version is null && versionRequired) errors.Add(new("consent.agreementVersion", "is required: which ACH agreement text the borrower accepted"));
        else if (version?.Length > 50) errors.Add(new("consent.agreementVersion", "can be at most 50 characters"));
    }

    // ---- Shared ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Q-102: no changes through the API while a person has an identity theft claim that's open or confirmed
    /// (thieves often change the email and bank account first). The reply doesn't say why, so the claim stays private;
    /// staff can still make changes on the website. Reading is still allowed.
    /// </summary>
    public const string OnHoldMessage = "changes to this account can't be made online right now; the borrower should call us";

    private static AccountRequestException OnHold() => new([new("", OnHoldMessage)]);

    private static void Require(bool allowed, string what)
    {
        if (!allowed) throw new UnauthorizedAccessException($"This API key isn't allowed to {what}.");
    }

    /// <summary>A change is only ever saved as the key's own user, never as SYSTEM (which skips the permission check).</summary>
    private void RequireActingAs(AccountCaller caller)
    {
        if (caller.AppUserId is not { } userId || currentUser.UserId != userId)
            throw new InvalidOperationException("Account changes must be saved as the API key's own user.");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
