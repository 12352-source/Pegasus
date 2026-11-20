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

/// <summary>Nacha transaction codes for the entries this system writes (consumer debits, and the offsetting credit of a balanced file).</summary>
public static class AchTransactionCodes
{
    public const string CheckingDebit = "27", SavingsDebit = "37", CheckingCredit = "22";

    public static string DebitFor(string accountType) => accountType == BankAccountTypes.Savings ? SavingsDebit : CheckingDebit;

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
    public string Status { get; set; } = AchEntryStatuses.Built;
    public string? Problem { get; set; }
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
