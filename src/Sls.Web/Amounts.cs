using System.Globalization;

namespace Sls.Web;

/// <summary>How amounts are shown on the pages.</summary>
public static class Amounts
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Accrued interest is kept to 6 decimals (rounded to cents only when a payment is applied), so it's shown in
    /// dollars and cents like every other amount, with the exact figure after it when that isn't whole cents:
    /// "$0.00 (exactly $0.004796)". Rounded half up, as on bills.
    /// </summary>
    public static string AccruedInterest(decimal amount)
    {
        var cents = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var shown = cents.ToString("C", Us);
        return cents == amount ? shown : $"{shown} (exactly {amount.ToString("$#,##0.00####", Us)})";
    }
}
