using System.Text.RegularExpressions;

namespace Sls.Domain;

/// <summary>
/// The merge fields of late-schedule emails and letters (docs/02-data-model.md, "Late-schedule emails and letters"): in an email they are
/// <c>{braces}</c> in the subject and body, in a late-letter PDF they are the form field names. Unknown names are refused on upload.
/// </summary>
public static partial class LateNoticeRules
{
    public static readonly IReadOnlyList<string> Fields =
    [
        "AccountNumber", "LoanNumber", "RoleCode", "SourceAccountNumber", "FirstName", "MiddleInitial", "LastName",
        "AddressLine1", "AddressLine2", "AddressLine3", "City", "StateProvince", "PostalCode", "Country", "LenderName", "BorrowerCallCenterPhone",
        "NextPaymentDueDate", "ScheduledPayment", "AmountPastDue", "DaysPastDue", "LateFeeAmount", "OtherFeesAmount", "PrincipalBalance", "InterestAccrued", "TodayDate",
    ];

    public static readonly IReadOnlySet<string> TemplateFields = new HashSet<string>(Fields, StringComparer.Ordinal);

    /// <summary>A notice must print these, so it can be matched to the person and loan (CLAUDE.md).</summary>
    public static readonly IReadOnlyList<string> RequiredFields = ["AccountNumber", "LoanNumber", "RoleCode"];

    [GeneratedRegex(@"\{([^{}\s]+)\}")]
    private static partial Regex Merge();

    /// <summary>The distinct <c>{names}</c> used in <paramref name="text"/>.</summary>
    public static List<string> UsedFields(string? text) =>
        text is null ? [] : Merge().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Replaces each known <c>{name}</c> with its value (blank if the value is empty); anything unknown is left as typed.</summary>
    public static string Render(string text, IReadOnlyDictionary<string, string?> values) =>
        Merge().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var value) ? value ?? "" : m.Value);

    /// <summary>The problems with an email's subject and body: unknown <c>{names}</c> and required ones that never appear.</summary>
    public static List<string> EmailProblems(string? subject, string? body)
    {
        var used = UsedFields(subject).Concat(UsedFields(body)).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        var unknown = used.Where(n => !TemplateFields.Contains(n)).OrderBy(n => n).ToList();
        if (unknown.Count > 0) problems.Add($"Unknown merge field{(unknown.Count > 1 ? "s" : "")}: {string.Join(", ", unknown.Select(n => "{" + n + "}"))}.");
        var missing = RequiredFields.Where(n => !used.Contains(n)).ToList();
        if (missing.Count > 0) problems.Add($"The email must include {string.Join(", ", missing.Select(n => "{" + n + "}"))} (it must print the account number, loan number and role code).");
        return problems;
    }
}
