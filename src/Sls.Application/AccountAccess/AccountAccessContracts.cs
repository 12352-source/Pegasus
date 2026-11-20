using Sls.Application.LoanLoad;

namespace Sls.Application.AccountAccess;

// The Account Access API's requests and replies (docs/04-loan-load-api.md, "Account access", Q-101): what a borrower
// portal or the agency's own system may read and change. JSON names are these property names in camelCase.
//
// Requests are classes, not records, on purpose: a record's ToString() prints every value, so logging one by
// accident would write bank account numbers to the log (the same rule as the loan load contracts).

/// <summary>Who is calling: an active API key, checked by the API before anything here runs.</summary>
/// <param name="AppUserId">The user its changes are saved and audited as. Null only on a view-only key made before Q-101.</param>
public sealed record AccountCaller(int ApiClientId, string AgencyCode, bool CanViewAccounts, bool CanUpdateContact, bool CanUpdateAch, int? AppUserId)
{
    public static AccountCaller From(ApiClientSummary c) =>
        new(c.ApiClientId, c.AgencyCode, c.CanViewAccounts, c.CanUpdateContact, c.CanUpdateAch, c.AppUserId);
}

/// <summary>
/// A change to a person's contact details. Leave a part out (null) to keep it as it is. Name, SSN, date of birth
/// and driver license can't be changed through the API.
/// </summary>
public sealed class ContactUpdateRequest
{
    /// <summary>The new email address. It can be changed but not removed.</summary>
    public string? Email { get; set; }
    /// <summary>Replaces the person's primary address (the one letters and bills go to).</summary>
    public AddressDetails? MailingAddress { get; set; }
    /// <summary>Replaces all of the person's phones: 1 to 3, the first is the primary one.</summary>
    public List<PhoneDetails>? Phones { get; set; }
}

/// <summary>The borrower's online consent to an ACH change (NACHA "WEB" entries, Q-73).</summary>
public sealed class AchConsent
{
    /// <summary>When the borrower agreed, in UTC.</summary>
    public DateTime? AgreedAtUtc { get; set; }
    /// <summary>The borrower's IP address when they agreed.</summary>
    public string? IpAddress { get; set; }
    /// <summary>Which version of the ACH agreement text they accepted. Optional when stopping ACH.</summary>
    public string? AgreementVersion { get; set; }
}

/// <summary>Signs the loan up for ACH, or replaces its bank account if it's already on ACH.</summary>
public sealed class AchSignUpRequest
{
    public string? RoutingNumber { get; set; }
    public string? AccountNumber { get; set; }
    /// <summary>"checking" or "savings" (any capitals). Left out = checking.</summary>
    public string? AccountType { get; set; }
    public AchConsent? Consent { get; set; }
}

/// <summary>Takes the loan off ACH: back to paper bills, and the ACH rate discount is put back (Q-13).</summary>
public sealed class AchStopRequest
{
    public AchConsent? Consent { get; set; }
}

/// <summary>A request was refused. Nothing was saved. Messages never repeat the values sent.</summary>
public sealed class AccountRequestException(IReadOnlyList<LoadError> errors) : Exception(string.Join("; ", errors.Select(e => $"{e.Field} {e.Message}")))
{
    public IReadOnlyList<LoadError> Errors { get; } = errors;
}

// ---- Replies ---------------------------------------------------------------------------------------------------

/// <param name="AsOfDate">The business date the money figures are worked out for (today, US Central).</param>
/// <param name="InterestRate">The annual rate charged today, in percent (after any ACH discount).</param>
/// <param name="InterestOwed">Interest through yesterday, to the cent.</param>
/// <param name="PayoffAmount">What pays the loan off today: principal + interest owed + late fees owed.</param>
/// <param name="DailyInterest">One more day's interest at today's rate and principal, to the cent. Payoff on a later day ≈ payoff + days × this.</param>
/// <param name="ScheduledPaymentAmount">The payment due on the next due date.</param>
/// <param name="PaymentMethod">ACH or PAPER.</param>
/// <param name="AchAccount">The bank account's last 4 digits, e.g. "•••• 6789", when on ACH.</param>
/// <param name="RecentPayments">The last 10 payments received, newest first, reversed ones included and marked.</param>
public sealed record LoanAccountView(
    string LoanNumber, string SourceLoanId, string? SourceAccountNumber, string LenderCode, string LoanTypeCode, string LoanStatus,
    DateOnly LoanOpenDate, decimal OriginalPrincipalAmount, DateOnly AsOfDate,
    string RateType, decimal InterestRate, decimal PrincipalBalance, decimal InterestOwed, decimal LateFeesOwed, decimal PayoffAmount, decimal DailyInterest,
    DateOnly? NextPaymentDueDate, decimal ScheduledPaymentAmount, int DaysPastDue, decimal AmountPastDue, DateOnly? DateLastPaid,
    string PaymentMethod, string? AchRoutingNumber, string? AchAccount, bool InBillingGroup,
    IReadOnlyList<LoanPartyView> People, IReadOnlyList<PaymentView> RecentPayments);

/// <param name="Role">B borrower, C cosigner, R reference.</param>
public sealed record LoanPartyView(string AccountNumber, string Role, byte Sequence, string FirstName, string LastName);

/// <param name="Source">A ACH, C check, O other.</param>
public sealed record PaymentView(DateOnly EffectiveDate, decimal TotalAmount, decimal PrincipalAmount, decimal InterestAmount, decimal LateFeeAmount,
    string Source, bool IsReversed);

/// <param name="Loans">Only the caller's agency's loans the person is on.</param>
public sealed record PersonContactView(
    string AccountNumber, string FirstName, string? MiddleInitial, string LastName, string? Email,
    AddressView? MailingAddress, IReadOnlyList<PhoneView> Phones, IReadOnlyList<PersonLoanView> Loans);

/// <param name="ReturnedMail">NONE, RETURNED or BAD: mail to this address came back.</param>
public sealed record AddressView(string Type, string CountryCode, string Line1, string? Line2, string? Line3, string City,
    string? StateProvince, string? PostalCode, string ReturnedMail);

public sealed record PhoneView(string Number, string Type, bool IsPrimary);

public sealed record PersonLoanView(string LoanNumber, string SourceLoanId, string Role, string LoanStatus);
