using System.Text.RegularExpressions;

namespace Sls.Domain;

/// <summary>Formats for addresses, phones, emails and SSNs received from other systems.</summary>
public static partial class ContactRules
{
    /// <summary>US states, DC, and the territories and military "states" the USPS accepts.</summary>
    public static readonly IReadOnlySet<string> UsStates = new HashSet<string>
    {
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "DC", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS",
        "KY", "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC",
        "ND", "OH", "OK", "OR", "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
        "AS", "GU", "MP", "PR", "VI", "AA", "AE", "AP",
    };

    public static bool IsUsZip(string? zip) => zip is not null && UsZip().IsMatch(zip);

    /// <summary>International (E.164) form: + then 8 to 15 digits, e.g. +15125550100.</summary>
    public static bool IsPhoneNumber(string? number) => number is not null && E164().IsMatch(number);

    /// <summary>A light check only: something@something.something, no spaces.</summary>
    public static bool IsEmail(string? email) => email is not null && Email().IsMatch(email);

    public static bool IsSsn(string? ssn) => ssn is { Length: 9 } && ssn.All(char.IsAsciiDigit);

    [GeneratedRegex(@"^\d{5}(-\d{4})?$")]
    private static partial Regex UsZip();

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")]
    private static partial Regex E164();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex Email();
}
