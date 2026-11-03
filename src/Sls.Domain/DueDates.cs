namespace Sls.Domain;

/// <summary>Due date rules (docs/02-data-model.md, "Due date rules"). Due days are 1–28 only.</summary>
public static class DueDates
{
    public const int LastDueDay = 28;

    /// <summary>
    /// The first payment due date: interest start + the program's days to first payment. A date on
    /// the 29th, 30th or 31st moves to the 1st of the next month, so every later due date exists.
    /// </summary>
    public static DateOnly FirstDueDate(DateOnly interestStartDate, int daysToFirstPayment)
    {
        var date = interestStartDate.AddDays(daysToFirstPayment);
        return date.Day > LastDueDay ? new DateOnly(date.Year, date.Month, 1).AddMonths(1) : date;
    }
}
