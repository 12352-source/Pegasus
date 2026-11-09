using System.Globalization;
using System.Text;

namespace Sls.Application.Reporting;

/// <summary>CSV downloads for the reports: opens in Excel as UTF-8, and text can't be taken for a formula.</summary>
internal static class ReportCsv
{
    public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Amount(decimal value) => value.ToString("0.00####", CultureInfo.InvariantCulture);

    public static byte[] Build(string[] header, IEnumerable<string[]> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows.Prepend(header))
            sb.Append(string.Join(",", row.Select(Quote))).Append("\r\n");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(); // the BOM makes Excel read it as UTF-8

        // Quotes a value, and stops Excel treating text that starts with = + - @ (or a tab or carriage return before one) as a formula.
        static string Quote(string value)
        {
            if (value.Length > 0 && "=+-@\t\r".Contains(value[0]) && !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
