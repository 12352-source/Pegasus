using System.Text.RegularExpressions;

namespace Sls.Application.HelpAssistant;

/// <summary>One guide's slug, title and full Markdown text.</summary>
public sealed record HelpGuideText(string Slug, string Title, string Text);

/// <summary>A guide with how well it matches a question. <see cref="Matched"/> of <see cref="Asked"/> distinct question words were found.</summary>
public sealed record ScoredGuide(HelpGuideText Guide, int Score, int Matched, int Asked);

/// <summary>
/// Picks the guides that best match a question by keyword score (docs/11, section 3). The whole set is small, so no
/// vector database is needed; if this stops being enough, replace this class and nothing else.
/// </summary>
public static partial class HelpGuidePicker
{
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "of", "to", "in", "on", "at", "for", "from", "with", "by", "is", "are", "was", "were",
        "be", "do", "does", "did", "how", "what", "when", "where", "why", "which", "who", "can", "could", "should", "would",
        "i", "me", "my", "we", "you", "your", "it", "its", "this", "that", "there", "need", "want", "please", "pegasus",
        "if", "then", "so", "not", "no", "yes", "get", "use", "using", "make", "about", "into", "as", "up", "out", "have", "has",
    };

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Word();

    /// <summary>Lower-case words with a light stem (loans and loan match), leaving out filler words.</summary>
    public static IReadOnlyList<string> Tokens(string? text) =>
        Word().Matches((text ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => !Stop.Contains(w) && w.Length > 1).Select(Stem).ToList();

    private static string Stem(string w)
    {
        if (w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal)) return w[..^3] + "y";
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal)) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal)) return w[..^2];
        if (w.Length > 4 && w.EndsWith("es", StringComparison.Ordinal)) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) return w[..^1];
        return w;
    }

    /// <summary>Every guide that matches at least one question word, best first.</summary>
    public static IReadOnlyList<ScoredGuide> Rank(string question, IEnumerable<HelpGuideText> guides)
    {
        var asked = Tokens(question).Distinct().ToList();
        if (asked.Count == 0) return [];
        var scored = new List<ScoredGuide>();
        foreach (var guide in guides)
        {
            var title = Tokens(guide.Title).ToHashSet();
            var headings = new HashSet<string>();
            var body = new Dictionary<string, int>();
            foreach (var line in guide.Text.Split('\n'))
            {
                var isHeading = line.StartsWith('#');
                foreach (var t in Tokens(line))
                {
                    if (isHeading) headings.Add(t);
                    body[t] = body.GetValueOrDefault(t) + 1;
                }
            }
            // a guide whose whole title the question names ("payment" for Payments) beats one that only shares a word ("Payment Codes")
            int score = title.Count > 0 && title.All(asked.Contains) ? 8 : 0, matched = 0;
            foreach (var word in asked)
            {
                var s = (title.Contains(word) ? 6 : 0) + (headings.Contains(word) ? 3 : 0) + Math.Min(body.GetValueOrDefault(word), 4);
                if (s > 0) matched++;
                score += s;
            }
            if (matched > 0) scored.Add(new ScoredGuide(guide, score, matched, asked.Count));
        }
        return scored.OrderByDescending(s => s.Score).ThenBy(s => s.Guide.Title, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// True when the best guide is a real match: enough score, and at least half of the question's words found. Below
    /// this the model isn't called at all (docs/11, section 5, layer 1).
    /// </summary>
    public static bool IsConfident(ScoredGuide best) => best.Score >= 4 && best.Matched * 2 >= best.Asked;

    /// <summary>The Markdown split at its "##" headings: (heading, text). The part before the first heading has an empty heading.</summary>
    public static IReadOnlyList<(string Heading, string Text)> Sections(string markdown)
    {
        var sections = new List<(string, string)>();
        var heading = "";
        var text = new System.Text.StringBuilder();
        foreach (var line in markdown.Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (text.Length > 0) sections.Add((heading, text.ToString().Trim()));
                heading = line[3..].Trim();
                text.Clear();
            }
            else text.AppendLine(line.TrimEnd('\r'));
        }
        if (text.Length > 0) sections.Add((heading, text.ToString().Trim()));
        return sections;
    }
}
