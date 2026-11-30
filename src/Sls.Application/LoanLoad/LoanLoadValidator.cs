using Sls.Domain;

namespace Sls.Application.LoanLoad;

/// <summary>The lenders, programs and rate schedules a batch is checked against (loaded once per batch).</summary>
internal sealed record ReferenceData(
    IReadOnlyDictionary<string, Lender> LendersByCode,
    IReadOnlyDictionary<string, LoanProgram> ProgramsByCode,
    IReadOnlyDictionary<Guid, List<VariableRateEntry>> RateEntriesBySchedule)
{
    /// <summary>The rate a new loan on this program gets (Q-58), or null if the program can't supply one.</summary>
    public decimal? RateFor(LoanProgram program, DateOnly interestStartDate) => program.RateType == RateTypes.Fixed
        ? program.FixedInterestRate
        : program.VariableRateScheduleId is { } id && RateEntriesBySchedule.TryGetValue(id, out var entries)
            ? VariableRateRules.RateOn(entries, interestStartDate)
            : null;
}

/// <summary>
/// Checks one loan from a batch against docs/04-loan-load-api.md. Every problem is reported with
/// its field path, and no message contains the value that was sent.
/// </summary>
internal sealed class LoanLoadValidator(ReferenceData reference, DateOnly today)
{
    public const int MaxReferences = 3;

    private readonly List<LoadError> _errors = [];

    public static List<LoadError> Check(LoanLoadItem loan, string path, ReferenceData reference, DateOnly today)
    {
        var v = new LoanLoadValidator(reference, today);
        v.CheckLoan(loan, path);
        return v._errors;
    }

    private void Add(string field, string message) => _errors.Add(new LoadError(field, message));

    private void CheckLoan(LoanLoadItem loan, string p)
    {
        Text(loan.SourceLoanId, $"{p}.sourceLoanId", 50, required: true);
        Text(loan.SourceAccountNumber, $"{p}.sourceAccountNumber", 50);

        Lender? lender = null;
        LoanProgram? program = null;
        if (Text(loan.LenderCode, $"{p}.lenderCode", 10, required: true) is { } lenderCode
            && !reference.LendersByCode.TryGetValue(lenderCode, out lender))
            Add($"{p}.lenderCode", "no lender has this code");
        if (Text(loan.LoanTypeCode, $"{p}.loanTypeCode", 10, required: true) is { } typeCode)
        {
            if (!reference.ProgramsByCode.TryGetValue(typeCode, out program)) Add($"{p}.loanTypeCode", "no loan program has this code");
            else if (lender is not null && program.LenderId != lender.LenderId) Add($"{p}.loanTypeCode", "this program belongs to a different lender");
        }

        Required(loan.LoanOpenDate, $"{p}.loanOpenDate");
        Required(loan.InterestStartDate, $"{p}.interestStartDate");
        Money(loan.OriginalPrincipalAmount, $"{p}.originalPrincipalAmount", mustBePositive: true);
        Money(loan.PrincipalBalance, $"{p}.principalBalance", mustBePositive: true);

        // The academic period (R-122): a month and a year, "yyyy-MM". Required only where the program says so.
        var periodStart = Month(loan.AcademicPeriodStart, $"{p}.academicPeriodStart", program?.AcademicPeriodRequired == true);
        var periodEnd = Month(loan.AcademicPeriodEnd, $"{p}.academicPeriodEnd", program?.AcademicPeriodRequired == true);
        if (periodStart is { } from && periodEnd is { } to && to < from) Add($"{p}.academicPeriodEnd", "can't be before the academic period start");

        // The program supplies the rate (Q-58); these are set-up problems on our side, reported on the program.
        if (program is not null && loan.InterestStartDate is { } interestStart)
        {
            if (reference.RateFor(program, interestStart) is not { } rate)
                Add($"{p}.loanTypeCode", program.RateType == RateTypes.Fixed
                    ? "this program has no fixed interest rate set up yet"
                    : "this program's rate schedule has no rate for the interest start date");
            else if (rate == 0 && !program.ZeroRateAllowed)
                Add($"{p}.loanTypeCode", "this program's rate on the interest start date is 0%, which the program doesn't allow");
        }

        // A program that loads deferred (R-76): repayment starts on the date sent, or after the program's default number of months (Q-131 a).
        if (program?.LoadsIntoDefermentTypeCode is not null && loan.InterestStartDate is { } deferredStart)
        {
            if (loan.RepaymentTriggerDate is null && program.DefaultDefermentMonths is null or 0)
                Add($"{p}.repaymentTriggerDate", "is required: this program loads loans deferred and has no default length set");
            else if (DefermentRules.RepaymentTriggerDate(loan.RepaymentTriggerDate, today, program.DefaultDefermentMonths) <= deferredStart)
                Add($"{p}.repaymentTriggerDate", "must be after the interest start date");
        }

        // Optional (Q-88): what's missing is worked out by the load. What's sent must still fit the program.
        if (loan.PaymentTerm is { } term && program?.LoadsIntoDefermentTypeCode is null)
        {
            if (term.ExpectedPaymentAmount is not null
                && Money(term.ExpectedPaymentAmount, $"{p}.paymentTerm.expectedPaymentAmount", mustBePositive: true) is { } amount
                && program is not null && amount < program.MinimumPaymentAmount)
                Add($"{p}.paymentTerm.expectedPaymentAmount", "is less than the program's minimum payment");
            if (term.NumberOfPayments < 1) Add($"{p}.paymentTerm.numberOfPayments", "must be at least 1");
            else if (program is not null && term.NumberOfPayments > program.MaximumRepaymentTermMonths)
                Add($"{p}.paymentTerm.numberOfPayments", "is more than the program's maximum term");
        }

        if (loan.Borrower is null) Add($"{p}.borrower", "is required");
        else CheckPerson(loan.Borrower, $"{p}.borrower", ssnRequired: true);
        if (loan.Cosigner is not null) CheckPerson(loan.Cosigner, $"{p}.cosigner", ssnRequired: true);

        var references = loan.References ?? [];
        if (references.Count > MaxReferences) Add($"{p}.references", $"can have at most {MaxReferences} people");
        for (var i = 0; i < references.Count; i++)
        {
            if (references[i] is null) Add($"{p}.references[{i}]", "is empty");
            else CheckPerson(references[i], $"{p}.references[{i}]", ssnRequired: false);
        }

        // Nobody can hold two roles on the same loan.
        var ssns = new[] { ($"{p}.cosigner.ssn", loan.Cosigner?.Ssn) }
            .Concat(references.Select((r, i) => ($"{p}.references[{i}].ssn", r?.Ssn)));
        var seen = new HashSet<string>();
        if (loan.Borrower?.Ssn?.Trim() is { Length: > 0 } borrowerSsn) seen.Add(borrowerSsn);
        foreach (var (field, ssn) in ssns)
            if (ssn?.Trim() is { Length: > 0 } s && !seen.Add(s)) Add(field, "is the same person as someone else on this loan");
    }

    private void CheckPerson(PersonDetails person, string p, bool ssnRequired)
    {
        Text(person.FirstName, $"{p}.firstName", 50, required: true);
        Text(person.LastName, $"{p}.lastName", 50, required: true);
        Text(person.MiddleInitial, $"{p}.middleInitial", 1);
        Text(person.GenerationCode, $"{p}.generationCode", 1);
        if (person.DateOfBirth > today) Add($"{p}.dateOfBirth", "can't be in the future");

        var ssn = person.Ssn?.Trim();
        if (string.IsNullOrEmpty(ssn)) { if (ssnRequired) Add($"{p}.ssn", "is required"); }
        else if (!ContactRules.IsSsn(ssn)) Add($"{p}.ssn", "must be 9 digits, with no dashes or spaces");

        if (person.DriverLicense is { } license)
        {
            Text(license.Number, $"{p}.driverLicense.number", 30, required: true);
            if (license.State?.Trim() is not { Length: 2 } state || !state.All(char.IsAsciiLetterUpper))
                Add($"{p}.driverLicense.state", "must be the 2-letter issuing state");
        }

        if (Text(person.Email, $"{p}.email", 254) is { } email && !ContactRules.IsEmail(email))
            Add($"{p}.email", "isn't a valid email address");

        var addresses = person.Addresses ?? [];
        for (var i = 0; i < addresses.Count; i++)
        {
            var a = addresses[i];
            var ap = $"{p}.addresses[{i}]";
            if (a is null) { Add(ap, "is empty"); continue; }
            Code(a.Type ?? AddressTypes.Mailing, $"{ap}.type", AddressTypes.All);
            var country = a.CountryCode?.Trim() ?? "US";
            if (country.Length != 2 || !country.All(char.IsAsciiLetterUpper)) Add($"{ap}.countryCode", "must be 2 capital letters, e.g. US");
            Text(a.Line1, $"{ap}.line1", 100, required: true);
            Text(a.Line2, $"{ap}.line2", 100);
            Text(a.Line3, $"{ap}.line3", 100);
            Text(a.City, $"{ap}.city", 60, required: true);
            if (country == "US")
            {
                if (!ContactRules.UsStates.Contains(a.StateProvince?.Trim() ?? "")) Add($"{ap}.stateProvince", "must be a 2-letter US state code");
                if (!ContactRules.IsUsZip(a.PostalCode?.Trim())) Add($"{ap}.postalCode", "must be a ZIP code: 12345 or 12345-6789");
            }
            else
            {
                Text(a.StateProvince, $"{ap}.stateProvince", 60);
                Text(a.PostalCode, $"{ap}.postalCode", 20);
            }
        }

        var phones = person.Phones ?? [];
        for (var i = 0; i < phones.Count; i++)
        {
            var ph = phones[i];
            var pp = $"{p}.phones[{i}]";
            if (ph is null) { Add(pp, "is empty"); continue; }
            if (!ContactRules.IsPhoneNumber(ph.Number?.Trim())) Add($"{pp}.number", "must be in international form, e.g. +15125550100");
            Code(ph.Type ?? PhoneTypes.Mobile, $"{pp}.type", PhoneTypes.All);
        }
    }

    /// <summary>Trimmed text, or null when blank. Reports a missing required value or one that's too long.</summary>
    private string? Text(string? value, string field, int maxLength, bool required = false)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            if (required) Add(field, "is required");
            return null;
        }
        if (text.Length > maxLength)
        {
            Add(field, $"can be at most {maxLength} characters");
            return null;
        }
        return text;
    }

    private string? Code(string? value, string field, string[] allowed)
    {
        var code = value?.Trim();
        if (string.IsNullOrEmpty(code)) Add(field, "is required");
        else if (!allowed.Contains(code)) Add(field, "must be one of " + string.Join(", ", allowed));
        else return code;
        return null;
    }

    /// <summary>A month and year sent as <c>yyyy-MM</c>, returned as the first day of that month (R-122).</summary>
    private DateOnly? Month(string? value, string field, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) Add(field, "is required: this program needs the academic period");
            return null;
        }
        if (!AcademicPeriods.TryParse(value, out var month))
        {
            Add(field, "must be a month and year as yyyy-MM, for example 2025-09");
            return null;
        }
        return month;
    }

    private void Required<T>(T? value, string field) where T : struct
    {
        if (value is null) Add(field, "is required");
    }

    private decimal? Money(decimal? value, string field, bool mustBePositive)
    {
        if (value is not { } amount) Add(field, "is required");
        else if (mustBePositive && amount <= 0) Add(field, "must be more than 0");
        else if (decimal.Round(amount, 2) != amount) Add(field, "can have at most 2 decimal places");
        else if (amount >= 100_000_000_000_000_000m) Add(field, "is too large");
        else return amount;
        return null;
    }
}
