using System.Text.RegularExpressions;

namespace Sls.Application.HelpAssistant;

/// <summary>One guide's slug, title and full Markdown text. <paramref name="BestHeading"/> is set by the picker: the section that best matches the question.</summary>
public sealed record HelpGuideText(string Slug, string Title, string Text, string? BestHeading = null);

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

    /// <summary>Lower-case words with a light stem (loans and loan match), leaving out filler words. "Borrower" is "person" (the guides say person).</summary>
    public static IReadOnlyList<string> Tokens(string? text) =>
        Word().Matches((text ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => !Stop.Contains(w) && w.Length > 1).Select(Stem).Select(Synonym).ToList();

    // staff say add, enter, create or post for the same act; the guides use whichever fits the page
    private static string Synonym(string w) => w switch
    {
        "borrower" or "customer" => "person",
        "post" or "enter" or "create" or "insert" or "new" => "add",
        _ => w,
    };

    private static string Stem(string w)
    {
        if (w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal)) return w[..^3] + "y";
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal)) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal)) return w[..^2];
        if (w.Length > 4 && w.EndsWith("es", StringComparison.Ordinal)) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) return w[..^1];
        return w;
    }

    /// <summary>
    /// Every guide that matches at least one question word, best first. The unit that is scored is a <b>section</b>
    /// (a "##" heading and what's under it), because that is what answers a how-to question; a guide scores as its
    /// best section, and says which one. Words are weighted by how rare they are across all sections: "note" says far
    /// more than "loan" or "add", which are on almost every page.
    /// </summary>
    public static IReadOnlyList<ScoredGuide> Rank(string question, IEnumerable<HelpGuideText> guides)
    {
        var asked = Tokens(question).Distinct().ToList();
        if (asked.Count == 0) return [];

        var units = new List<Unit>();
        foreach (var guide in guides)
        {
            var title = Tokens(guide.Title).ToHashSet();
            foreach (var (heading, text) in Sections(guide.Text))
            {
                var body = new Dictionary<string, int>();
                foreach (var t in Tokens(text)) body[t] = body.GetValueOrDefault(t) + 1;
                units.Add(new Unit(guide, heading, title, Tokens(heading).ToHashSet(), body));
            }
        }

        var idf = asked.ToDictionary(w => w, w =>
        {
            var df = units.Count(u => u.Has(w));
            return df == 0 ? 0.0 : Math.Log(1 + (double)units.Count / df);
        });

        var best = new Dictionary<string, (double Score, int Matched, Unit Unit)>();
        foreach (var u in units)
        {
            double score = 0;
            var matched = 0;
            foreach (var w in asked)
            {
                if (!u.Has(w)) continue;
                matched++;
                // a word in the heading counts triple, in the guide's title double, plus a little for how often the section says it
                score += idf[w] * (1 + (u.Headings.Contains(w) ? 2 : 0) + (u.Title.Contains(w) ? 1 : 0) + Math.Log(1 + u.Body.GetValueOrDefault(w)));
            }
            // a heading made mostly of the question's words ("post a payment to a loan") beats a longer one that only contains them
            if (u.Headings.Count > 0) score *= 1 + 0.3 * u.Headings.Count(asked.Contains) / u.Headings.Count;
            // a guide whose whole title the question names ("payment" for Payments) beats one that only shares a word ("Payment Codes")
            if (u.Title.Count > 0 && u.Title.All(asked.Contains)) score += 2 * u.Title.Sum(t => idf[t]);
            if (matched > 0 && (!best.TryGetValue(u.Guide.Slug, out var b) || score > b.Score)) best[u.Guide.Slug] = (score, matched, u);
        }
        return best.Values
            .OrderByDescending(b => b.Score).ThenBy(b => b.Unit.Guide.Title, StringComparer.Ordinal)
            .Select(b => new ScoredGuide(b.Unit.Guide with { BestHeading = b.Unit.Heading.Length > 0 ? b.Unit.Heading : null }, (int)Math.Round(b.Score * 10), b.Matched, asked.Count))
            .ToList();
    }

    private sealed record Unit(HelpGuideText Guide, string Heading, HashSet<string> Title, HashSet<string> Headings, Dictionary<string, int> Body)
    {
        public bool Has(string word) => Body.ContainsKey(word) || Headings.Contains(word) || Title.Contains(word);
    }

    /// <summary>
    /// True when the best guide is a real match: enough score, and at least half of the question's words found. Below
    /// this the model isn't called at all (docs/11, section 5, layer 1).
    /// </summary>
    public static bool IsConfident(ScoredGuide best) => best.Score >= 10 && best.Matched * 2 >= best.Asked;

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
