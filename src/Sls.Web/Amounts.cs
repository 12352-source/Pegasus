using System.Globalization;

namespace Sls.Web;

/// <summary>How amounts are shown on the pages.</summary>
public static class Amounts
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Accrued interest, in dollars and cents like every other amount (Q-29: each day's interest is rounded to the cent).</summary>
    public static string AccruedInterest(decimal amount) => amount.ToString("C", Us);
}
