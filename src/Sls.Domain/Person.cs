namespace Sls.Domain;

/// <summary>A borrower, cosigner or reference. The role lives on <see cref="LoanParty"/>.</summary>
public class Person : AuditableEntity
{
    public int PersonId { get; set; }

    /// <summary>10 digits: 9-digit counter + Luhn check digit. Assigned by this system.</summary>
    public string AccountNumber { get; set; } = "";

    public string FirstName { get; set; } = "";
    public string? MiddleInitial { get; set; }
    public string LastName { get; set; } = "";
    public string? GenerationCode { get; set; }       // Metro 2: J, S, 2, 3...
    public DateOnly? DateOfBirth { get; set; }

    [Sensitive] public byte[]? Ssn { get; set; }      // encrypted
    public byte[]? SsnHmac { get; set; }              // one-way hash, for finding a person by SSN without decrypting
    public string? SsnLast4 { get; set; }             // masked display ***-**-1234

    [Sensitive] public byte[]? DriverLicenseNumber { get; set; } // encrypted
    public string? DriverLicenseState { get; set; }

    public string? Email { get; set; }

    // Identity theft claim (Q-78). Which loans it covers is LoanParty.IdentityTheftAffected.
    public string IdentityTheftStatus { get; set; } = IdentityTheftStatuses.None;
    public DateOnly? IdentityTheftClaimedDate { get; set; }
    public DateOnly? IdentityTheftDecidedDate { get; set; }
    public int? IdentityTheftDecidedByUserId { get; set; }   // set by the system when confirmed / not upheld

    public List<PersonAddress> Addresses { get; set; } = [];
    public List<PersonPhone> Phones { get; set; } = [];
    public List<LoanParty> LoanParties { get; set; } = [];
}

public class PersonAddress : AuditableEntity
{
    public int PersonAddressId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;

    public string AddressType { get; set; } = AddressTypes.Mailing;
    public string CountryCode { get; set; } = "US";   // ISO 3166-1 alpha-2
    public string AddressLine1 { get; set; } = "";
    public string? AddressLine2 { get; set; }
    public string? AddressLine3 { get; set; }
    public string City { get; set; } = "";
    public string? StateProvince { get; set; }        // US: 2-letter state
    public string? PostalCode { get; set; }           // US: 12345 or 12345-6789
    public string ReturnedMailCode { get; set; } = ReturnedMailCodes.None;
    public DateOnly? ReturnedMailDate { get; set; }
    public bool IsPrimary { get; set; }
}

public class PersonPhone : AuditableEntity
{
    public int PersonPhoneId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;

    public string PhoneNumber { get; set; } = "";     // E.164, e.g. +14025551234
    public string PhoneType { get; set; } = PhoneTypes.Mobile;
    public bool IsPrimary { get; set; }
}

/// <summary>
/// A freeform note staff wrote about a person (Q-66). Permanent: never edited or deleted.
/// The author and time are the standard Created columns.
/// </summary>
public class PersonNote : AuditableEntity
{
    public const int MaxLength = 4000;

    public int PersonNoteId { get; set; }
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;

    /// <summary>Optional: one of the person's loans the note is about.</summary>
    public int? LoanId { get; set; }
    public Loan? Loan { get; set; }

    public string NoteText { get; set; } = "";
}
