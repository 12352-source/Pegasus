using Sls.Application.LoanLoad;
using Sls.Domain;

namespace Sls.Web.Components.Shared;

/// <summary>
/// One person on the Loan Entry form (Q-80): what staff type in, with one address and one phone. Turned into
/// the Loan Load API's <see cref="PersonDetails"/> on submit; the load itself checks every value.
/// </summary>
public sealed class PersonEntryForm
{
    public string? FirstName { get; set; }
    public string? MiddleInitial { get; set; }
    public string? LastName { get; set; }
    public string? GenerationCode { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Ssn { get; set; }
    public string? DriverLicenseNumber { get; set; }
    public string? DriverLicenseState { get; set; }
    public string? Email { get; set; }
    public string AddressType { get; set; } = AddressTypes.Mailing;
    public string CountryCode { get; set; } = "US";
    public string? Line1 { get; set; }
    public string? Line2 { get; set; }
    public string? City { get; set; }
    public string? StateProvince { get; set; }
    public string? PostalCode { get; set; }
    public string? PhoneNumber { get; set; }
    public string PhoneType { get; set; } = PhoneTypes.Mobile;

    /// <summary>The SSN as the load wants it: dashes and spaces typed for readability are dropped.</summary>
    public string? CleanSsn => Blank(Ssn?.Replace("-", "").Replace(" ", ""));

    public PersonDetails ToDetails() => new()
    {
        FirstName = FirstName, MiddleInitial = Blank(MiddleInitial), LastName = LastName, GenerationCode = Blank(GenerationCode),
        DateOfBirth = DateOfBirth, Ssn = CleanSsn, Email = Blank(Email),
        DriverLicense = Blank(DriverLicenseNumber) is { } number ? new DriverLicenseDetails { Number = number, State = DriverLicenseState?.Trim().ToUpperInvariant() } : null,
        Addresses = new[] { Line1, Line2, City, StateProvince, PostalCode }.All(string.IsNullOrWhiteSpace) ? [] :
        [
            new AddressDetails
            {
                Type = AddressType, CountryCode = CountryCode.Trim().ToUpperInvariant(), Line1 = Line1, Line2 = Blank(Line2),
                City = City, StateProvince = StateProvince?.Trim().ToUpperInvariant(), PostalCode = Blank(PostalCode),
            },
        ],
        Phones = Blank(PhoneNumber) is { } phone ? [new PhoneDetails { Number = InternationalPhone(phone), Type = PhoneType }] : [],
    };

    /// <summary>
    /// "(512) 555-0100" or "512-555-0100" → "+15125550100", the form the load wants. Anything else is passed on
    /// as typed (minus spaces and punctuation), so the load can say what's wrong with it.
    /// </summary>
    public static string InternationalPhone(string typed)
    {
        var digits = new string(typed.Where(char.IsAsciiDigit).ToArray());
        if (typed.TrimStart().StartsWith('+')) return "+" + digits;
        return digits.Length switch
        {
            10 => "+1" + digits,
            11 when digits[0] == '1' => "+" + digits,
            _ => digits,
        };
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
