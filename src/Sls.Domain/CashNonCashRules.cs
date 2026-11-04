namespace Sls.Domain;

/// <summary>The business day and the cash/non-cash check (docs/09-reports.md).</summary>
public static class CashNonCashRules
{
    /// <summary>
    /// The business day that ended at the latest cutoff on or before <paramref name="localNow"/>, and that
    /// cutoff (both in the business time zone). Each day starts at the previous day's cutoff, so a midnight
    /// cutoff ends the previous calendar day and a 17:00 cutoff ends the same one.
    /// </summary>
    public static (DateOnly Day, DateTime CutoffLocal) LastEndedDay(DateTime localNow, TimeOnly cutoff)
    {
        var todaysCutoff = localNow.Date + cutoff.ToTimeSpan();
        var latest = localNow >= todaysCutoff ? todaysCutoff : todaysCutoff.AddDays(-1);
        return (DateOnly.FromDateTime(latest.AddTicks(-1)), latest);
    }

    /// <summary>
    /// Null when the day's transactions explain the balance change exactly; otherwise the advice type.
    /// <paramref name="anyTransaction"/> is whether any of the day's rows changed this balance at all.
    /// </summary>
    public static string? Advice(decimal balanceChange, decimal transactionTotal, bool anyTransaction)
    {
        if (balanceChange == transactionTotal) return null;
        if (!anyTransaction) return AdviceTypes.NoTransaction;
        return balanceChange == 0 ? AdviceTypes.NoBalanceChange : AdviceTypes.AmountDiffers;
    }
}
