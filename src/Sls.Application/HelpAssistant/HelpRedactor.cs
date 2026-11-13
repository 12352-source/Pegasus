using System.Text.RegularExpressions;

namespace Sls.Application.HelpAssistant;

/// <summary>Text after redaction, and whether anything was removed.</summary>
public sealed record RedactionResult(string Text, bool Changed);

/// <summary>
/// Scrubs anything that looks like borrower data from free text before it leaves the server (docs/11, section 4).
/// Names cannot be detected by a pattern; the on-screen note and the fact that nothing is stored cover that.
/// The order matters: the more specific patterns run before the general "long run of digits" rule.
/// </summary>
public static class HelpRedactor
{
    private static readonly (Regex Pattern, string Replacement)[] Rules =
    [
        (new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled), "[email removed]"),
        // phone: 10 digits with the usual punctuation, e.g. (402) 555-1234, 402-555-1234, 402.555.1234
        (new(@"(?<!\d)(?:\+?1[-. ]?)?(?:\(\d{3}\)\s?|\d{3}[-. ])\d{3}[-. ]\d{4}(?!\d)", RegexOptions.Compiled), "[phone removed]"),
        // date of birth: a year from 1900 to 2009 (recent dates are normal in how-to questions)
        (new(@"(?<!\d)(?:19\d{2}|200\d)[-/.]\d{1,2}[-/.]\d{1,2}(?!\d)", RegexOptions.Compiled), "[date removed]"),
        (new(@"(?<!\d)\d{1,2}[-/.]\d{1,2}[-/.](?:19\d{2}|200\d)(?!\d)", RegexOptions.Compiled), "[date removed]"),
        // SSN: 9 digits, with or without dashes or spaces
        (new(@"(?<!\d)\d{3}[- ]?\d{2}[- ]?\d{4}(?!\d)", RegexOptions.Compiled), "[SSN removed]"),
        // number + street word, e.g. "123 Main Street"
        (new(@"\b\d{1,6}\s+(?:[A-Za-z0-9.]+\s+){0,3}?(?:St|Street|Ave|Avenue|Rd|Road|Blvd|Boulevard|Dr|Drive|Ln|Lane|Ct|Court|Way|Pl|Place|Pkwy|Parkway|Hwy|Highway)\b\.?", RegexOptions.Compiled | RegexOptions.IgnoreCase), "[address removed]"),
        // account (10), loan (8), bank, routing, license: any other run of 8 or more digits
        (new(@"(?<!\d)\d{8,}(?!\d)", RegexOptions.Compiled), "[number removed]"),
    ];

    public static RedactionResult Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new RedactionResult("", false);
        var result = text;
        foreach (var (pattern, replacement) in Rules) result = pattern.Replace(result, replacement);
        return new RedactionResult(result, !ReferenceEquals(result, text) && result != text);
    }
}
