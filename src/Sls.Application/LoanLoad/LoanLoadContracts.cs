namespace Sls.Application.LoanLoad;

// The Loan Load API's request and response (docs/04-loan-load-api.md). The JSON names are these
// property names in camelCase. Everything is nullable so a missing value becomes a clear error on
// that loan instead of rejecting the whole batch.
//
// These are classes, not records, on purpose: a record's ToString() prints every value, so logging
// one by accident would write SSNs and bank account numbers to the log.

public sealed class LoanLoadRequest
{
    public string? BatchId { get; set; }
    public List<LoanLoadItem>? Loans { get; set; }
}

public sealed class LoanLoadItem
{
    public string? SourceLoanId { get; set; }
    public string? SourceAccountNumber { get; set; }
    public string? LenderCode { get; set; }
    public string? LoanTypeCode { get; set; }
    public DateOnly? LoanOpenDate { get; set; }
    public decimal? OriginalPrincipalAmount { get; set; }
    /// <summary>
    /// Optional (R-122): the month and year the grant or scholarship starts and ends, as <c>yyyy-MM</c> (for example <c>2025-09</c>).
    /// Required only when the loan program says so.
    /// </summary>
    public string? AcademicPeriodStart { get; set; }
    public string? AcademicPeriodEnd { get; set; }
    public decimal? PrincipalBalance { get; set; }
    public DateOnly? InterestStartDate { get; set; }
    // No rate fields: the loan program decides the rate (Q-58). No payment method or bank details:
    // loans start on paper billing and borrowers sign up for ACH in this system (Q-13).
    /// <summary>Optional (Q-88): missing terms, or terms that don't pay off, are worked out by the load.</summary>
    public PaymentTermDetails? PaymentTerm { get; set; }
    /// <summary>
    /// Optional (R-77, Q-131 a): the day repayment starts. Used only by a program that loads deferred; without it the date is the load date plus
    /// the program's default number of months. A payment term sent for a deferred loan is ignored with a warning.
    /// </summary>
    public DateOnly? RepaymentTriggerDate { get; set; }
    public PersonDetails? Borrower { get; set; }
    public PersonDetails? Cosigner { get; set; }
    public List<PersonDetails>? References { get; set; }
}

public sealed class PaymentTermDetails
{
    public decimal? ExpectedPaymentAmount { get; set; }
    public int? NumberOfPayments { get; set; }
}

public sealed class PersonDetails
{
    public string? FirstName { get; set; }
    public string? MiddleInitial { get; set; }
    public string? LastName { get; set; }
    public string? GenerationCode { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Ssn { get; set; }
    public DriverLicenseDetails? DriverLicense { get; set; }
    public string? Email { get; set; }
    public List<AddressDetails>? Addresses { get; set; }
    public List<PhoneDetails>? Phones { get; set; }
}

public sealed class DriverLicenseDetails
{
    public string? Number { get; set; }
    public string? State { get; set; }
}

public sealed class AddressDetails
{
    public string? Type { get; set; }
    public string? CountryCode { get; set; }
    public string? Line1 { get; set; }
    public string? Line2 { get; set; }
    public string? Line3 { get; set; }
    public string? City { get; set; }
    public string? StateProvince { get; set; }
    public string? PostalCode { get; set; }
}

public sealed class PhoneDetails
{
    public string? Number { get; set; }
    public string? Type { get; set; }
}

/// <param name="Field">Where the problem is, e.g. "loans[0].borrower.ssn".</param>
/// <param name="Message">What's wrong. Never repeats the value sent.</param>
public sealed record LoadError(string Field, string Message);

/// <param name="Warnings">What the load changed or wants the sender to know (Q-88), e.g. a payment raised so the terms pay off.</param>
/// <param name="PaymentTerm">The terms a loaded loan was actually given.</param>
public sealed record LoanLoadItemResult(
    string SourceLoanId, string Status, string? LoanNumber, string? BorrowerAccountNumber,
    IReadOnlyList<LoadError> Errors,
    IReadOnlyList<LoadError> Warnings, LoadedPaymentTerm? PaymentTerm);

public sealed record LoadedPaymentTerm(decimal ExpectedPaymentAmount, int NumberOfPayments, DateOnly FirstPaymentDueDate);

public sealed record LoanLoadResponse(
    string BatchId, int Received, int Loaded, int Duplicates, int Rejected, IReadOnlyList<LoanLoadItemResult> Results);
