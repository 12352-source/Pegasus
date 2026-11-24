namespace Sls.Domain;

/// <summary>Whether a borrower's bank account is checking or savings: it decides the entry's transaction code (docs/02-data-model.md, "ACH files").</summary>
public static class BankAccountTypes
{
    public const string Checking = "C", Savings = "S";
    public static readonly string[] All = [Checking, Savings];

    public static string Label(string? code) => code switch { Checking => "Checking", Savings => "Savings", _ => "" };
}

public static class AchFileDirections
{
    public const string Origination = "O", Return = "R";
    public static readonly string[] All = [Origination, Return];
}

public static class AchFileStatuses
{
    public const string Built = "BUILT", Downloaded = "DOWNLOADED", Loaded = "LOADED", Rejected = "REJECTED";
    public static readonly string[] All = [Built, Downloaded, Loaded, Rejected];
}

public static class AchEntryStatuses
{
    public const string Built = "BUILT", Posted = "POSTED", Returned = "RETURNED", Changed = "CHANGED", Problem = "PROBLEM";
    public static readonly string[] All = [Built, Posted, Returned, Changed, Problem];
}

/// <summary>What Nacha allows when a returned debit is sent again (reinitiated), as decided 2026-11-23 (docs/02-data-model.md, "Retries").</summary>
public static class AchRetryRules
{
    /// <summary>The most times one returned debit may be reinitiated, whatever the return rule's own Retries number says.</summary>
    public const int MaxRetries = 2;
    /// <summary>A retry must be sent within this many days of the original debit's effective date.</summary>
    public const int MaxDaysAfterOriginal = 180;
    /// <summary>Nacha requires this company entry description in the batch header of reinitiated entries.</summary>
    public const string EntryDescription = "RETRY PYMT";
}

/// <summary>Nacha transaction codes for the entries this system writes (consumer debits, and the offsetting credit of a balanced file).</summary>
public static class AchTransactionCodes
{
    public const string CheckingDebit = "27", SavingsDebit = "37", CheckingCredit = "22", CheckingPrenote = "28", SavingsPrenote = "38";

    public static string DebitFor(string accountType) => accountType == BankAccountTypes.Savings ? SavingsDebit : CheckingDebit;

    /// <summary>The $0 test entry for a checking (28) or savings (38) account.</summary>
    public static string PrenoteFor(string accountType) => accountType == BankAccountTypes.Savings ? SavingsPrenote : CheckingPrenote;

    public static bool IsPrenote(string code) => code is "28" or "38";

    /// <summary>27, 28, 37 and 38 take money out of the receiver's account; 22, 23, 32 and 33 put money in.</summary>
    public static bool IsDebit(string code) => code is "27" or "28" or "37" or "38";
    public static bool IsCredit(string code) => code is "22" or "23" or "32" or "33";
}

/// <summary>
/// One ACH file: built by the nightly job (Direction O) or loaded from the bank (Direction R). Docs/02-data-model.md, "AchFile".
/// The exact bytes are kept encrypted, because the file holds bank account numbers.
/// </summary>
public class AchFile : AuditableEntity
{
    public int AchFileId { get; set; }
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public string Direction { get; set; } = AchFileDirections.Origination;
    public string FileName { get; set; } = "";
    public string? FileIdModifier { get; set; }
    public DateOnly? EffectiveEntryDate { get; set; }
    public int EntryCount { get; set; }
    public decimal TotalDebit { get; set; }
    /// <summary>SHA-256 of the exact bytes, in hex: a file already built or loaded is recognised.</summary>
    public string ContentHash { get; set; } = "";
    [NotAudited] public byte[] Content { get; set; } = [];
    public string Status { get; set; } = AchFileStatuses.Built;
    public string? Problem { get; set; }
    /// <summary>Set by staff when a refused file or a failed write has been dealt with (it then leaves the exceptions list).</summary>
    public DateOnly? ResolvedDate { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
}

/// <summary>
/// One entry in a built file (docs/02-data-model.md, "AchEntry"): a loan's or a billing group's debit for one bill. Never edited
/// except its status and the payment it was posted as. The bank numbers are read when the file is built, never copied here.
/// </summary>
public class AchEntry : AuditableEntity
{
    public int AchEntryId { get; set; }
    public int AchFileId { get; set; }
    public AchFile AchFile { get; set; } = null!;
    public int? LoanId { get; set; }
    public int? BillingGroupId { get; set; }
    /// <summary>The ACH bill this debit is for. One entry per bill, ever.</summary>
    public int? BillingStatementId { get; set; }
    /// <summary>The 15 digits: the ODFI's 8-digit ID and a 7-digit sequence. Unique; saved before the file is written and never made again.</summary>
    public string TraceNumber { get; set; } = "";
    public string EntryClass { get; set; } = AchEntryClasses.Ppd;
    public string TransactionCode { get; set; } = AchTransactionCodes.CheckingDebit;
    public decimal Amount { get; set; }
    public bool IsPrenote { get; set; }
    public int? LoanAchAuthorizationId { get; set; }
    public int? PaymentId { get; set; }
    public int? GroupPaymentId { get; set; }
    /// <summary>Set on a retry: the returned debit this entry tries again (Q-163, staff re-debit 2026-11-23). One retry per debit, ever.</summary>
    public int? RetryOfAchEntryId { get; set; }
    /// <summary>Set by staff on a returned debit to have it tried again in the next file; the nightly job builds the retry.</summary>
    public DateOnly? RetryRequestedDate { get; set; }
    public int? RetryRequestedByUserId { get; set; }
    public string? RetryNote { get; set; }
    /// <summary>Why a requested retry was not sent (for example the borrower now owes less); the request is cleared and staff may ask again.</summary>
    public string? RetryProblem { get; set; }
    public string Status { get; set; } = AchEntryStatuses.Built;
    public string? Problem { get; set; }
    public DateOnly? ResolvedDate { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
}

/// <summary>
/// Banking days for ACH: not a weekend and not a Federal Reserve holiday (docs/02-data-model.md, Q-74, Q-165 a). A holiday on a Sunday is
/// observed the Monday after; one on a Saturday is not observed (the Reserve Banks are open the Friday before).
/// </summary>
public static class BankingDays
{
    public static bool IsBankingDay(DateOnly day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    public static bool IsHoliday(DateOnly day)
    {
        // The Monday after a holiday that falls on a Sunday is a holiday too; a holiday on a Saturday is not observed.
        if (day.DayOfWeek == DayOfWeek.Monday && FixedHolidays(day.Year).Contains(day.AddDays(-1))) return true;
        return day.DayOfWeek != DayOfWeek.Saturday && Holidays(day.Year).Contains(day);
    }

    /// <summary>The last banking day on or before <paramref name="day"/>.</summary>
    public static DateOnly OnOrBefore(DateOnly day)
    {
        while (!IsBankingDay(day)) day = day.AddDays(-1);
        return day;
    }

    /// <summary>The first banking day on or after <paramref name="day"/>.</summary>
    public static DateOnly OnOrAfter(DateOnly day)
    {
        while (!IsBankingDay(day)) day = day.AddDays(1);
        return day;
    }

    /// <summary>The first banking day after <paramref name="day"/>.</summary>
    public static DateOnly NextAfter(DateOnly day) => OnOrAfter(day.AddDays(1));

    /// <summary>How many banking days fall after <paramref name="from"/> up to and including <paramref name="to"/> (0 if <paramref name="to"/> isn't later).</summary>
    public static int Between(DateOnly from, DateOnly to)
    {
        var n = 0;
        for (var day = from.AddDays(1); day <= to; day = day.AddDays(1))
            if (IsBankingDay(day)) n++;
        return n;
    }

    /// <summary>The banking day <paramref name="count"/> banking days after <paramref name="day"/> (a prenote's wait, R-26).</summary>
    public static DateOnly Add(DateOnly day, int count)
    {
        for (var i = 0; i < count; i++) day = NextAfter(day);
        return day;
    }

    private static IEnumerable<DateOnly> FixedHolidays(int year) =>
        [new(year, 1, 1), new(year, 6, 19), new(year, 7, 4), new(year, 11, 11), new(year, 12, 25)];

    private static IEnumerable<DateOnly> Holidays(int year)
    {
        foreach (var day in FixedHolidays(year)) yield return day;
        yield return Nth(year, 1, DayOfWeek.Monday, 3);   // Martin Luther King Jr. Day
        yield return Nth(year, 2, DayOfWeek.Monday, 3);   // Washington's Birthday
        yield return Last(year, 5, DayOfWeek.Monday);     // Memorial Day
        yield return Nth(year, 9, DayOfWeek.Monday, 1);   // Labor Day
        yield return Nth(year, 10, DayOfWeek.Monday, 2);  // Columbus Day
        yield return Nth(year, 11, DayOfWeek.Thursday, 4); // Thanksgiving Day
    }

    private static DateOnly Nth(int year, int month, DayOfWeek weekday, int n)
    {
        var day = new DateOnly(year, month, 1);
        while (day.DayOfWeek != weekday) day = day.AddDays(1);
        return day.AddDays(7 * (n - 1));
    }

    private static DateOnly Last(int year, int month, DayOfWeek weekday)
    {
        var day = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        while (day.DayOfWeek != weekday) day = day.AddDays(-1);
        return day;
    }
}

public static class AchReturnDispositions
{
    /// <summary>The payment was reversed.</summary>
    public const string Reversed = "REVERSED";
    /// <summary>The debit had not been posted yet, so there was nothing to reverse; the entry is marked returned.</summary>
    public const string Noted = "NOTED";
    /// <summary>No entry of ours has that trace number: listed as an exception (R-115).</summary>
    public const string Unmatched = "UNMATCHED";
    /// <summary>Needs a person: the amount differs, the payment can't be reversed, or the return rule says review.</summary>
    public const string Review = "REVIEW";
    /// <summary>The same return was already applied; nothing more was done.</summary>
    public const string Duplicate = "DUPLICATE";
    public static readonly string[] All = [Reversed, Noted, Unmatched, Review, Duplicate];
}

/// <summary>What a return code does (docs/02-data-model.md, "AchReturnRule", R-113).</summary>
public static class AchReturnActions
{
    /// <summary>The borrower stays on ACH; the returned debit may be tried again (staff, not automatic).</summary>
    public const string Retry = "RETRY";
    /// <summary>The loan or billing group is taken off ACH (the rate discount put back).</summary>
    public const string StopAch = "STOPACH";
    /// <summary>As StopAch, and the return is listed for staff or Compliance.</summary>
    public const string Review = "REVIEW";
    public const string None = "NONE";
    public static readonly string[] All = [Retry, StopAch, Review, None];
}

public static class AchNotificationStatuses
{
    public const string Pending = "PENDING", Applied = "APPLIED", Rejected = "REJECTED";
    public static readonly string[] All = [Pending, Applied, Rejected];
}

/// <summary>One returned entry in a loaded bank file (docs/02-data-model.md, "AchReturn"). Kept for audit; the raw records are encrypted because they hold the account number.</summary>
public class AchReturn : AuditableEntity
{
    public int AchReturnId { get; set; }
    public int AchFileId { get; set; }
    public AchFile AchFile { get; set; } = null!;
    /// <summary>The debit it was matched to; empty = unmatched.</summary>
    public int? AchEntryId { get; set; }
    public string OriginalTraceNumber { get; set; } = "";
    public string ReturnTraceNumber { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string? AddendaInformation { get; set; }
    public DateOnly? DateOfDeath { get; set; }
    [NotAudited] public byte[] RawRecords { get; set; } = [];
    /// <summary>SHA-256 of return trace + original trace + reason code + amount: a repeated item, even in another file, is applied once.</summary>
    public string DuplicateKey { get; set; } = "";
    public string Disposition { get; set; } = AchReturnDispositions.Reversed;
    public string? ReturnRuleAction { get; set; }
    public string? Problem { get; set; }
    public DateOnly? ResolvedDate { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
}

/// <summary>A bank's correction for future debits (docs/02-data-model.md, "AchNotificationOfChange"). It never changes a payment. Applied only by staff, with the audit history.</summary>
public class AchNotificationOfChange : AuditableEntity
{
    public int AchNotificationId { get; set; }
    public int AchFileId { get; set; }
    public AchFile AchFile { get; set; } = null!;
    public int? AchEntryId { get; set; }
    public string OriginalTraceNumber { get; set; } = "";
    public string NoticeTraceNumber { get; set; } = "";
    public string ChangeCode { get; set; } = "";
    /// <summary>The corrected routing or account number: encrypted.</summary>
    [NotAudited] public byte[] CorrectedData { get; set; } = [];
    [NotAudited] public byte[] RawRecords { get; set; } = [];
    public string DuplicateKey { get; set; } = "";
    public string Status { get; set; } = AchNotificationStatuses.Pending;
    public int? ReviewedByUserId { get; set; }
    public DateOnly? ReviewedDate { get; set; }
    public string? ReviewNote { get; set; }
}

/// <summary>
/// What the bank actually settled for one lender's debits on one effective entry date, typed in by staff from the bank's report (docs/02-data-model.md, "AchSettlement",
/// Q-162 d, decided 2026-11-24). Pegasus reads no bank's settlement report; the Daily totals panel compares this with the net it expected.
/// </summary>
public class AchSettlement : AuditableEntity
{
    public int AchSettlementId { get; set; }
    public int LenderId { get; set; }
    public Lender Lender { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public decimal SettledAmount { get; set; }
}

/// <summary>What happens after a return code, as data staff keep, not code (docs/02-data-model.md, "AchReturnRule", R-113).</summary>
public class AchReturnRule : AuditableEntity
{
    public string ReasonCode { get; set; } = "";
    public string Description { get; set; } = "";
    public string Action { get; set; } = AchReturnActions.Review;
    /// <summary>For Retry: how many times a debit may be retried (limited by the authorization and Nacha's reinitiation rules).</summary>
    public byte? MaxRetries { get; set; }
    public bool ChargeReturnedFee { get; set; }
    public bool IsActive { get; set; } = true;
}
