namespace Sls.Domain;

// Code values stored in the database. Each class's All list becomes a CHECK constraint,
// so a bad code can't be saved even by a direct SQL update.

public static class RateTypes
{
    public const string Fixed = "F", Variable = "V";
    public static readonly string[] All = [Fixed, Variable];
}

public static class LateFeeTypes
{
    public const string Fixed = "F", Percent = "P", None = "N";
    public static readonly string[] All = [Fixed, Percent, None];
}

/// <summary>How a loan program forgives (R-117, docs/01): one method for the whole program.</summary>
public static class ForgivenessMethods
{
    public const string None = "NONE", Fixed = "FIXED", Percent = "PERCENT", Service = "SERVICE";
    public static readonly string[] All = [None, Fixed, Percent, Service];
    public static string Describe(string method) => method switch
    {
        Fixed => "A fixed dollar amount",
        Percent => "A percentage of the original amount",
        Service => "Service obligation",
        _ => "No forgiveness",
    };
}

/// <summary>What a stop-and-refund refunds when the service is completed (R-103c): all payments made, or only the part forgiven.</summary>
public static class RefundBases
{
    public const string AllPayments = "A", ForgivenPart = "F";
    public static readonly string[] All = [AllPayments, ForgivenPart];
}

public static class LoanStatuses
{
    public const string Active = "ACTIVE", PaidOff = "PAIDOFF", Closed = "CLOSED", Deferred = "DEFERRED";
    public static readonly string[] All = [Active, PaidOff, Closed, Deferred];
}

public static class PaymentMethods
{
    public const string Ach = "A", PaperBill = "P";
    public static readonly string[] All = [Ach, PaperBill];
}

public static class PartyRoles
{
    public const string Borrower = "B", Cosigner = "C", Reference = "R";
    public static readonly string[] All = [Borrower, Cosigner, Reference];
}

public static class PhoneTypes
{
    public const string Mobile = "M", Home = "H", Work = "W";
    public static readonly string[] All = [Mobile, Home, Work];
}

public static class AddressTypes
{
    public const string Mailing = "MAILING", Permanent = "PERMANENT", Other = "OTHER";
    public static readonly string[] All = [Mailing, Permanent, Other];
}

public static class ReturnedMailCodes
{
    public const string None = "NONE", Returned = "RETURNED", Bad = "BAD";
    public static readonly string[] All = [None, Returned, Bad];
}

public static class DelinquencyActionCodes
{
    public const string Email = "EMAIL", Call = "CALL", Letter = "LETTER", LateFee = "LATEFEE";
    public static readonly string[] All = [Email, Call, Letter, LateFee];
}

public static class DelinquencyActionStatuses
{
    public const string Pending = "PENDING", Done = "DONE", Failed = "FAILED", Cancelled = "CANCELLED";
    public static readonly string[] All = [Pending, Done, Failed, Cancelled];
}

public static class PaymentSources
{
    public const string Ach = "A", Check = "C", Other = "O";
    public static readonly string[] All = [Ach, Check, Other];
}

public static class CorrespondenceChannels
{
    public const string Email = "E", Letter = "L", Bill = "B", LateLetter = "N"; // Q-97: a monthly bill template; 2026-11-18: a late-schedule letter
    public static readonly string[] All = [Email, Letter, Bill, LateLetter];
}

public static class BillTypes
{
    public const string Ach = "A", Paper = "P";
    public static readonly string[] All = [Ach, Paper];
}

/// <summary>
/// A monthly bill's place in printing (Q-97). HELD: kept but not put in the print folder (no usable address). CANCELLED: the loan was deferred
/// for that due date (Q-135 d), so the bill (and its ACH debit) is void; kept for the record.
/// </summary>
public static class BillPrintStatuses
{
    public const string Ready = "READY", Printed = "PRINTED", Mailed = "MAILED", Held = "HELD", Replaced = "REPLACED", Cancelled = "CANCELLED";
    public static readonly string[] All = [Ready, Printed, Mailed, Held, Replaced, Cancelled];
}

/// <summary>Field permission levels: N none, I inquiry (view only), U update.</summary>
public static class AccessLevels
{
    public const string None = "N", Inquiry = "I", Update = "U";
    public static readonly string[] All = [None, Inquiry, Update];
}

public static class Metro2FileStatuses
{
    public const string Built = "BUILT", Sent = "SENT", Accepted = "ACCEPTED", Rejected = "REJECTED";
    public static readonly string[] All = [Built, Sent, Accepted, Rejected];
}

public static class PrintStatuses
{
    public const string Ready = "READY", Printed = "PRINTED", Mailed = "MAILED";
    public static readonly string[] All = [Ready, Printed, Mailed];
}

public static class LoanLoadStatuses
{
    public const string Loaded = "LOADED", Duplicate = "DUPLICATE", Rejected = "REJECTED";
    public static readonly string[] All = [Loaded, Duplicate, Rejected];
}

/// <summary>Journal row types (Q-83). Payments and reversals are cash; everything else is non-cash.</summary>
public static class TransactionTypes
{
    public const string Load = "LOAD", Payment = "PAYMENT", Reversal = "REVERSAL", Interest = "INTEREST", Recalc = "RECALC",
        LateFee = "LATEFEE", FeeWaive = "FEEWAIVE", Adjust = "ADJUST", Fee = "FEE",
        /// <summary>A forgiveness payment (R-73, R-120) and its reversal: they change the balances but no money moves, so they are non-cash.</summary>
        Forgive = "FORGIVE", ForgiveReversal = "FORGIVEREV";
    public static readonly string[] All = [Load, Payment, Reversal, Interest, Recalc, LateFee, FeeWaive, Adjust, Fee, Forgive, ForgiveReversal];

    public static bool IsCash(string type) => type is Payment or Reversal;
}

/// <summary>The three balances the cash/non-cash check compares.</summary>
public static class BalanceNames
{
    public const string Principal = "PRINCIPAL", Interest = "INTEREST", LateFee = "LATEFEE", ReturnedFee = "RETURNED", SkipTraceFee = "SKIPTRACE";
    public static readonly string[] All = [Principal, Interest, LateFee, ReturnedFee, SkipTraceFee];
}

public static class AdviceTypes
{
    public const string NoTransaction = "NO_TRANSACTION", NoBalanceChange = "NO_BALANCE_CHANGE", AmountDiffers = "AMOUNT_DIFFERS";
    public static readonly string[] All = [NoTransaction, NoBalanceChange, AmountDiffers];
}

public static class AdviceStatuses
{
    public const string Open = "OPEN", Reviewed = "REVIEWED";
    public static readonly string[] All = [Open, Reviewed];
}

/// <summary>
/// How a payment's money is applied (Q-91): the standard order (late fees → interest → principal), or all of it to
/// one balance. A single-balance payment can't be more than that balance.
/// </summary>
public static class ApplicationMethods
{
    public const string Standard = "STANDARD", PrincipalOnly = "PRINCIPAL", InterestOnly = "INTEREST", LateFeeOnly = "LATEFEE";
    public static readonly string[] All = [Standard, PrincipalOnly, InterestOnly, LateFeeOnly];

    public static string Describe(string method) => method switch
    {
        PrincipalOnly => "Principal only",
        InterestOnly => "Interest only",
        LateFeeOnly => "Late fees only",
        _ => "Standard (late fees, other fees, interest, principal)",
    };
}

/// <summary>A payment term's Loan Repayment Disclosure (Q-88): waiting for the nightly letter run, or sent.</summary>
public static class DisclosureStatuses
{
    public const string Pending = "PENDING", Sent = "SENT";
    public static readonly string[] All = [Pending, Sent];
}

public static class AuditActions
{
    /// <summary>Reveal: someone viewed a sensitive value in full. No value is recorded.</summary>
    public const string Insert = "I", Update = "U", Delete = "D", Reveal = "V";
    public static readonly string[] All = [Insert, Update, Delete, Reveal];
}

/// <summary>A person's identity theft claim (Q-78).</summary>
public static class IdentityTheftStatuses
{
    public const string None = "NONE", Claimed = "CLAIMED", Confirmed = "CONFIRMED", NotUpheld = "NOTUPHELD";
    public static readonly string[] All = [None, Claimed, Confirmed, NotUpheld];

    /// <summary>While claimed or confirmed, affected loans aren't collected on and are reported differently.</summary>
    public static bool IsActive(string status) => status is Claimed or Confirmed;

    public static bool IsDecided(string status) => status is Confirmed or NotUpheld;
}

/// <summary>How one person's email or letter for a late-schedule step went (docs/02-data-model.md, "Late-schedule emails and letters").</summary>
public static class DeliveryStatuses
{
    public const string Sent = "SENT", Failed = "FAILED", Skipped = "SKIPPED";
    public static readonly string[] All = [Sent, Failed, Skipped];
}

/// <summary>Why a payment was reversed (Q-137). Returned = returned for insufficient funds (a bounced check or an ACH debit the bank returned): it offers the returned payment fee.</summary>
public static class ReversalReasons
{
    public const string Returned = "RETURNED", Error = "ERROR", Other = "OTHER";
    public static readonly string[] All = [Returned, Error, Other];

    public static string Label(string? code) => code switch
    {
        Returned => "Returned (insufficient funds)",
        Error => "Posted by mistake",
        Other => "Other",
        _ => "",
    };
}
