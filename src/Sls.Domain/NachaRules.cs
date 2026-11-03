namespace Sls.Domain;

/// <summary>Batch Header Service Class Codes.</summary>
public static class AchServiceClasses
{
    public const string Mixed = "200", CreditsOnly = "220", DebitsOnly = "225";
    public static readonly string[] All = [Mixed, CreditsOnly, DebitsOnly];
}

/// <summary>Standard Entry Class codes for consumer debits: how the borrower authorized them (Q-73).</summary>
public static class AchEntryClasses
{
    public const string Ppd = "PPD", Web = "WEB", Tel = "TEL";
    public static readonly string[] All = [Ppd, Web, Tel];
}

/// <summary>A lender's NACHA (ACH file) settings (docs/02-data-model.md, "Lender: NACHA fields").</summary>
public static class NachaRules
{
    public const byte MinimumPrenoteWaitDays = 3;   // NACHA: live entries no sooner than the third banking day
    public const byte MaximumPrenoteWaitDays = 30;
    public const byte MaximumDebitDaysBeforeDue = 15;

    /// <summary>What NACHA text fields may hold: capital letters, digits, space and a few punctuation marks.</summary>
    public static bool IsNachaText(string value) => value.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || " &-.,/()'".Contains(c));

    /// <summary>The lender's NACHA text fields, which are capitalised on save.</summary>
    public static IEnumerable<(string Label, Func<Lender, string?> Get, Action<Lender, string?> Set)> TextFields() =>
    [
        ("Destination name", l => l.AchImmediateDestinationName, (l, v) => l.AchImmediateDestinationName = v),
        ("Immediate origin", l => l.AchImmediateOrigin, (l, v) => l.AchImmediateOrigin = v),
        ("Origin name", l => l.AchImmediateOriginName, (l, v) => l.AchImmediateOriginName = v),
        ("Company name", l => l.AchCompanyName, (l, v) => l.AchCompanyName = v),
        ("Company ID", l => l.AchCompanyId, (l, v) => l.AchCompanyId = v),
        ("Entry description", l => l.AchCompanyEntryDescription, (l, v) => l.AchCompanyEntryDescription = v),
        ("Company discretionary data", l => l.AchCompanyDiscretionaryData, (l, v) => l.AchCompanyDiscretionaryData = v),
    ];

    /// <summary>Capitalises the text fields, then lists what's wrong. Lengths are checked against the columns.</summary>
    public static List<string> Normalize(Lender l)
    {
        var problems = new List<string>();
        foreach (var (label, get, set) in TextFields())
        {
            if (get(l) is not { } value) continue;
            set(l, value = value.ToUpperInvariant());
            if (!IsNachaText(value)) problems.Add($"{label} can only have letters, digits, spaces and & - . , / ( ) '.");
        }

        if (l.AchImmediateDestination is { } destination && !BankNumbers.IsValidRoutingNumber(destination))
            problems.Add("Immediate destination isn't a valid 9-digit ABA routing number.");
        if (l.AchOriginatingDfiId is { } dfi && (dfi.Length != 8 || !dfi.All(char.IsAsciiDigit)))
            problems.Add("Originating DFI ID must be 8 digits.");
        if (!AchServiceClasses.All.Contains(l.AchServiceClassCode)) problems.Add("Choose a service class code: 200, 220 or 225.");
        if (!AchEntryClasses.All.Contains(l.AchStandardEntryClass)) problems.Add("Choose an entry class: PPD, WEB or TEL.");

        if (l.AchBalancedFile)
        {
            if (l.AchServiceClassCode != AchServiceClasses.Mixed)
                problems.Add("A balanced file has an offsetting credit, so its service class code must be 200 (mixed).");
            if (l.AchRoutingNumber is null || l.AchAccountNumber is not { Length: > 0 })
                problems.Add("A balanced file credits the lender's own ACH account, so fill in the ACH routing and account numbers on the Details tab.");
        }
        if (l.AchPrenoteWaitDays is < MinimumPrenoteWaitDays or > MaximumPrenoteWaitDays)
            problems.Add($"Prenote wait must be {MinimumPrenoteWaitDays} to {MaximumPrenoteWaitDays} banking days.");
        return problems;
    }

    /// <summary>The settings a lender needs before its first ACH file is built.</summary>
    public static List<string> MissingLenderFields(Lender l)
    {
        var missing = new List<string>();
        void Need(string? value, string label) { if (string.IsNullOrWhiteSpace(value)) missing.Add(label); }
        Need(l.AchImmediateDestination, "immediate destination");
        Need(l.AchImmediateDestinationName, "destination name");
        Need(l.AchImmediateOrigin, "immediate origin");
        Need(l.AchImmediateOriginName, "origin name");
        Need(l.AchOriginatingDfiId, "originating DFI ID");
        Need(l.AchCompanyName, "company name");
        Need(l.AchCompanyId, "company ID");
        Need(l.AchCompanyEntryDescription, "entry description");
        return missing;
    }
}
