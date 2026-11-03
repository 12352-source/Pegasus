using Microsoft.EntityFrameworkCore;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Servicing;

/// <param name="Ssn">The last 4 digits, or all 9.</param>
public sealed record PersonSearch(string? AccountNumber, string? LastName, string? FirstName, string? Ssn, DateOnly? DateOfBirth)
{
    public bool IsEmpty => new[] { AccountNumber, LastName, FirstName, Ssn }.All(string.IsNullOrWhiteSpace) && DateOfBirth is null;
}

public sealed record PersonSummary(
    int PersonId, string AccountNumber, string FirstName, string LastName, DateOnly? DateOfBirth, string? SsnLast4, int LoanCount);

public sealed record PersonLoan(int LoanPartyId, int LoanId, string LoanNumber, string Role, string LoanStatus, string LoanTypeCode, bool IdentityTheftAffected);

/// <summary>What to do with an encrypted value (SSN, license, bank account) on save. It's never sent back to a page.</summary>
public sealed record SecretChange(bool Clear, string? NewValue)
{
    public static readonly SecretChange None = new(false, null);
    public bool Changes => Clear || !string.IsNullOrWhiteSpace(NewValue);
}

/// <summary>The People page (docs/05-website-pages.md): borrowers, cosigners and references.</summary>
public class PersonService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    ISsnHasher ssnHasher, SaveAllowances allowances, TimeProvider clock)
{
    public const int MaxResults = 200;

    public async Task<List<PersonSummary>> SearchAsync(PersonSearch s, CancellationToken ct = default)
    {
        if (s.IsEmpty) throw new ValidationException("Enter at least one thing to search by.");
        var set = await permissions.GetForCurrentUserAsync(ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.People.AsNoTracking();
        if (Trim(s.AccountNumber) is { } account) query = query.Where(p => p.AccountNumber == account);
        if (Trim(s.LastName) is { } last) query = query.Where(p => p.LastName.StartsWith(last));
        if (Trim(s.FirstName) is { } first) query = query.Where(p => p.FirstName.StartsWith(first));
        if (s.DateOfBirth is { } dob)
        {
            if (!set.CanView(nameof(Person), nameof(Person.DateOfBirth))) throw new ValidationException("You can't search by date of birth.");
            query = query.Where(p => p.DateOfBirth == dob);
        }
        if (Trim(s.Ssn)?.Replace("-", "") is { } ssn)
        {
            if (!set.CanView(nameof(Person), nameof(Person.Ssn))) throw new ValidationException("You can't search by SSN.");
            if (ssn.Length == 4 && ssn.All(char.IsAsciiDigit)) query = query.Where(p => p.SsnLast4 == ssn);
            else if (ContactRules.IsSsn(ssn))
            {
                var hash = ssnHasher.Hash(ssn); // compared by fingerprint: no SSN is decrypted to search
                query = query.Where(p => p.SsnHmac == hash);
            }
            else throw new ValidationException("Search by the last 4 digits of the SSN, or all 9.");
        }

        return await query.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).Take(MaxResults)
            .Select(p => new PersonSummary(p.PersonId, p.AccountNumber, p.FirstName, p.LastName, p.DateOfBirth, p.SsnLast4, p.LoanParties.Count))
            .ToListAsync(ct);
    }

    /// <summary>The person with addresses and phones (primary first).</summary>
    public async Task<Person?> GetAsync(int personId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Split: one query per list, so addresses × phones aren't multiplied into one result.
        var person = await db.People.AsNoTracking().Include(p => p.Addresses).Include(p => p.Phones).AsSplitQuery()
            .SingleOrDefaultAsync(p => p.PersonId == personId, ct);
        person?.Addresses.Sort((a, b) => (b.IsPrimary, a.PersonAddressId).CompareTo((a.IsPrimary, b.PersonAddressId)));
        person?.Phones.Sort((a, b) => (b.IsPrimary, a.PersonPhoneId).CompareTo((a.IsPrimary, b.PersonPhoneId)));
        return person;
    }

    public async Task<List<PersonLoan>> LoansAsync(int personId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LoanParties.AsNoTracking().Where(p => p.PersonId == personId).OrderBy(p => p.Loan.LoanNumber)
            .Select(p => new PersonLoan(p.LoanPartyId, p.LoanId, p.Loan.LoanNumber, p.Role, p.Loan.LoanStatus, p.Loan.LoanTypeCode, p.IdentityTheftAffected))
            .ToListAsync(ct);
    }

    public static string? MaskedSsn(Person p) => p.SsnLast4 is { } last4 ? "***-**-" + last4 : p.Ssn is { Length: > 0 } ? "***-**-****" : null;

    public string? MaskedLicense(Person p) =>
        p.DriverLicenseNumber is { Length: > 0 } data ? Masking.LastFour(protector.Unprotect(data)) : null;

    public async Task SaveAsync(Person edited, SecretChange ssn, SecretChange license, CancellationToken ct = default)
    {
        var set = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var person = await db.People.SingleOrDefaultAsync(p => p.PersonId == edited.PersonId, ct)
            ?? throw new ValidationException("This person has been deleted.");
        var entry = db.Entry(person);
        EntityEditing.CopyEdits(entry, edited, set, isNew: false);

        var problems = new List<string>();
        if (person.FirstName.Length == 0) problems.Add("Enter the first name.");
        if (person.LastName.Length == 0) problems.Add("Enter the last name.");
        if (person.DateOfBirth > DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)) problems.Add("Date of birth can't be in the future.");
        if (person.Email is { } email && !ContactRules.IsEmail(email)) problems.Add("Email isn't a valid email address.");
        if (person.DriverLicenseState is { } state && (state.Length != 2 || !state.All(char.IsAsciiLetterUpper)))
            problems.Add("Driver license state must be 2 capital letters.");

        if (ssn.Clear)
        {
            person.Ssn = person.SsnHmac = null;
            person.SsnLast4 = null;
        }
        else if (ssn.NewValue?.Trim().Replace("-", "") is { Length: > 0 } newSsn)
        {
            if (!ContactRules.IsSsn(newSsn)) problems.Add("SSN must be 9 digits.");
            else
            {
                var hash = ssnHasher.Hash(newSsn);
                if (await db.People.AsNoTracking().Where(p => p.SsnHmac == hash && p.PersonId != person.PersonId)
                        .Select(p => p.AccountNumber).FirstOrDefaultAsync(ct) is { } other)
                    problems.Add($"Account {other} already has this SSN. The same person can't have two accounts.");
                person.Ssn = protector.Protect(newSsn);
                person.SsnHmac = hash;
                person.SsnLast4 = newSsn[^4..];
            }
        }

        if (license.Clear) person.DriverLicenseNumber = null;
        else if (license.NewValue?.Trim() is { Length: > 0 } number)
        {
            if (number.Length > 30) problems.Add("Driver license number can be at most 30 characters.");
            else person.DriverLicenseNumber = protector.Protect(number);
        }
        if (person.DriverLicenseNumber is not null && person.DriverLicenseState is null) problems.Add("Enter the state that issued the driver license.");

        CheckIdentityTheft(person, problems);
        var decisionChanged = entry.Property(p => p.IdentityTheftStatus).IsModified;
        if (decisionChanged)
            person.IdentityTheftDecidedByUserId = IdentityTheftStatuses.IsDecided(person.IdentityTheftStatus) ? set.UserId : null;

        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        // Changing the SSN (which the guard checks) also updates its fingerprint and last 4. Changing the
        // identity theft status (also checked) records who made the decision.
        var follows = new List<FieldKey>();
        if (ssn.Changes && set.CanUpdate(nameof(Person), nameof(Person.Ssn)))
            follows.AddRange([new(nameof(Person), nameof(Person.SsnHmac)), new(nameof(Person), nameof(Person.SsnLast4))]);
        if (decisionChanged) follows.Add(new(nameof(Person), nameof(Person.IdentityTheftDecidedByUserId)));
        using (allowances.Allow([.. follows]))
            await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>The identity theft status and its dates agree (Q-78).</summary>
    private void CheckIdentityTheft(Person p, List<string> problems)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (!IdentityTheftStatuses.All.Contains(p.IdentityTheftStatus))
        {
            problems.Add("Choose an identity theft status.");
            return;
        }
        if (p.IdentityTheftStatus == IdentityTheftStatuses.None)
        {
            if (p.IdentityTheftClaimedDate is not null || p.IdentityTheftDecidedDate is not null)
                problems.Add("With no identity theft claim, leave the claimed and decided dates blank.");
            return;
        }

        if (p.IdentityTheftClaimedDate is not { } claimed) problems.Add("Enter the date the identity theft was claimed.");
        else if (claimed > today) problems.Add("The identity theft claimed date can't be in the future.");

        if (!IdentityTheftStatuses.IsDecided(p.IdentityTheftStatus))
        {
            if (p.IdentityTheftDecidedDate is not null) problems.Add("A claim still being investigated has no decided date. Leave it blank.");
        }
        else if (p.IdentityTheftDecidedDate is not { } decided) problems.Add("Enter the date the identity theft claim was decided.");
        else if (decided > today) problems.Add("The identity theft decided date can't be in the future.");
        else if (decided < p.IdentityTheftClaimedDate) problems.Add("The identity theft decided date can't be before the claimed date.");
    }

    /// <summary>Which of the person's loans their identity theft claim covers (Q-78), by LoanPartyId.</summary>
    public async Task SaveIdentityTheftLoansAsync(int personId, IReadOnlyDictionary<int, bool> affectedByLoanPartyId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var parties = await db.LoanParties.Where(p => p.PersonId == personId).ToListAsync(ct);
        foreach (var party in parties)
            if (affectedByLoanPartyId.TryGetValue(party.LoanPartyId, out var affected)) party.IdentityTheftAffected = affected;
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>A user's display name, e.g. for "decided by".</summary>
    public async Task<string?> UserNameAsync(int userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.AppUsers.AsNoTracking().Where(u => u.UserId == userId).Select(u => u.DisplayName).SingleOrDefaultAsync(ct);
    }

    /// <summary>Adds the address when its id is 0. Marking one primary unmarks the others.</summary>
    public Task SaveAddressAsync(PersonAddress edited, CancellationToken ct = default) =>
        SaveChildAsync(edited, edited.PersonAddressId, db => db.PersonAddresses, a => a.PersonAddressId, a => a.PersonId, a => a.IsPrimary,
            (a, primary) => a.IsPrimary = primary, CheckAddress, ct);

    public Task SavePhoneAsync(PersonPhone edited, CancellationToken ct = default) =>
        SaveChildAsync(edited, edited.PersonPhoneId, db => db.PersonPhones, p => p.PersonPhoneId, p => p.PersonId, p => p.IsPrimary,
            (p, primary) => p.IsPrimary = primary, CheckPhone, ct);

    public Task DeleteAddressAsync(int id, byte[] rowVersion, CancellationToken ct = default) =>
        DeleteChildAsync<PersonAddress>(id, rowVersion, ct);

    public Task DeletePhoneAsync(int id, byte[] rowVersion, CancellationToken ct = default) =>
        DeleteChildAsync<PersonPhone>(id, rowVersion, ct);

    private static void CheckAddress(PersonAddress a, List<string> problems)
    {
        if (!AddressTypes.All.Contains(a.AddressType)) problems.Add("Choose an address type.");
        if (a.CountryCode.Length != 2 || !a.CountryCode.All(char.IsAsciiLetterUpper)) problems.Add("Country must be 2 capital letters, e.g. US.");
        if (a.AddressLine1.Length == 0) problems.Add("Enter address line 1.");
        if (a.City.Length == 0) problems.Add("Enter the city.");
        if (a.CountryCode == "US")
        {
            if (!ContactRules.UsStates.Contains(a.StateProvince ?? "")) problems.Add("Enter a 2-letter US state code.");
            if (!ContactRules.IsUsZip(a.PostalCode)) problems.Add("Enter a ZIP code: 12345 or 12345-6789.");
        }
        if (!ReturnedMailCodes.All.Contains(a.ReturnedMailCode)) problems.Add("Choose a returned mail code.");
    }

    private static void CheckPhone(PersonPhone p, List<string> problems)
    {
        if (!ContactRules.IsPhoneNumber(p.PhoneNumber)) problems.Add("Phone numbers are in international form: + then 8 to 15 digits, e.g. +15125550100.");
        if (!PhoneTypes.All.Contains(p.PhoneType)) problems.Add("Choose a phone type.");
    }

    private async Task SaveChildAsync<T>(T edited, int id, Func<SlsDbContext, DbSet<T>> setOf, Func<T, int> idOf, Func<T, int> personIdOf,
        Func<T, bool> isPrimary, Action<T, bool> setPrimary, Action<T, List<string>> check, CancellationToken ct) where T : AuditableEntity, new()
    {
        var perms = await permissions.GetForCurrentUserAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var set = setOf(db);
        var isNew = id == 0;
        var row = isNew ? new T() : await set.FindAsync([id], ct) ?? throw new ValidationException("This row has been deleted.");
        var entry = isNew ? set.Add(row) : db.Entry(row);
        EntityEditing.CopyEdits(entry, edited, perms, isNew);

        var problems = new List<string>();
        check(row, problems);
        EntityEditing.CheckColumnSizes(entry, problems);
        EntityEditing.ThrowIfAny(problems);

        // Only one primary per person; the index is checked statement by statement, so unmark first.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (isPrimary(row))
        {
            var personId = personIdOf(row);
            var others = (await set.Where(o => EF.Property<int>(o, nameof(PersonAddress.PersonId)) == personId
                    && EF.Property<bool>(o, nameof(PersonAddress.IsPrimary))).ToListAsync(ct))
                .Where(o => !ReferenceEquals(o, row)).ToList();
            if (others.Count > 0)
            {
                setPrimary(row, false);
                others.ForEach(o => setPrimary(o, false));
                await EntityEditing.SaveAsync(db, ct);
                setPrimary(row, true);
            }
        }
        await EntityEditing.SaveAsync(db, ct);
        await tx.CommitAsync(ct);
    }

    private async Task DeleteChildAsync<T>(int id, byte[] rowVersion, CancellationToken ct) where T : AuditableEntity
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Set<T>().FindAsync([id], ct) is not { } row) return;
        db.Entry(row).Property(r => r.RowVersion).OriginalValue = rowVersion;
        db.Remove(row);
        await EntityEditing.SaveAsync(db, ct);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
