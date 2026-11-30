using System.Globalization;

namespace Sls.Domain;

/// <summary>
/// The academic period a grant or scholarship stands for (R-122): a start month and an end month. Each is kept as the first day of the
/// month, sent and typed as <c>yyyy-MM</c> (for example 2025-09), and shown as "Sep 2025".
/// </summary>
public static class AcademicPeriods
{
    /// <summary>Reads <c>yyyy-MM</c> (years 1900 to 2200) and returns the first day of that month.</summary>
    public static bool TryParse(string? text, out DateOnly firstOfMonth)
    {
        firstOfMonth = default;
        if (text is null) return false;
        var s = text.Trim();
        if (s.Length != 7 || s[4] != '-') return false;
        if (!int.TryParse(s.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(s.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || year is < 1900 or > 2200 || month is < 1 or > 12) return false;
        firstOfMonth = new DateOnly(year, month, 1);
        return true;
    }

    /// <summary>"Sep 2025", or an empty string for no date.</summary>
    public static string Show(DateOnly? month) => month is { } m ? m.ToString("MMM yyyy", CultureInfo.InvariantCulture) : "";

    /// <summary>"Sep 2025 – May 2026", "Sep 2025 –" when only the start is known, or an empty string.</summary>
    public static string Show(DateOnly? start, DateOnly? end) =>
        start is null && end is null ? ""
        : end is null ? Show(start) + " –"
        : start is null ? "– " + Show(end)
        : Show(start) + " – " + Show(end);

    /// <summary>The yyyy-MM text for a month, as typed on a page or sent by the API.</summary>
    public static string Text(DateOnly? month) => month is { } m ? m.ToString("yyyy-MM", CultureInfo.InvariantCulture) : "";
}
