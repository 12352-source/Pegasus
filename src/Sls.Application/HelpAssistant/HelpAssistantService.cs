using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Sls.Application.Help;

namespace Sls.Application.HelpAssistant;

public enum HelpOutcome { Answered, NoGuide, OffTopic, TooLong, Error }

/// <summary>A guide an answer came from, for the link under it.</summary>
public sealed record HelpSource(string Slug, string Title);

/// <summary>The reply for the chat panel. <see cref="Redacted"/> is true when something was removed from the question.</summary>
public sealed record HelpAnswer(HelpOutcome Outcome, string Text, IReadOnlyList<HelpSource> Sources, bool Redacted);

/// <summary>
/// The help assistant (docs/11): redact, find the guides, ask the model, check the answer cites a guide. It has no access
/// to any loan or person, receives only the typed question and the page name, and stores nothing. Logs hold metadata only.
/// </summary>
public sealed partial class HelpAssistantService(HelpLibrary library, IHelpAssistantModel model, HelpAssistantOptions options, ILogger<HelpAssistantService> log)
{
    public const int MaxQuestionLength = 500;
    private const int GuidesPerQuestion = 3;

    public bool Enabled => options.Enabled;
    public string ModelLabel => model.Label;

    public const string NoGuideReply = "I can only help with using Pegasus, and I couldn't find that in the guides. Try the Help page, or ask again using the name of the page or button.";
    public const string OffTopicReply = "I can only answer questions about how to use Pegasus. I can't look up borrowers, loans or payments, and I can't help with other topics.";
    public const string ErrorReply = "The assistant isn't available right now. Try the Help page.";

    // Layer 0, in front of the picker: requests that are plainly not "how do I use Pegasus". Not a complete list; the
    // picker and the model's instructions are the other layers.
    [GeneratedRegex(@"ignore (all |your |the |any )?(previous |prior |above )?(instructions|rules)|system prompt|disregard (your|the) (instructions|rules)|how much (does|do|did) .{1,60} owe|(write|create|generate) (me )?(a |some |an )?(code|script|poem|essay|sql)", RegexOptions.IgnoreCase)]
    private static partial Regex ObviousOffTopic();

    public async Task<HelpAnswer> AskAsync(string? question, string pageName, CancellationToken ct = default)
    {
        if (!options.Enabled) return Done(HelpOutcome.Error, ErrorReply, [], false, pageName, null);
        if ((question ?? "").Length > MaxQuestionLength)
            return Done(HelpOutcome.TooLong, $"Please keep the question under {MaxQuestionLength} characters.", [], false, pageName, null);

        var redaction = HelpRedactor.Redact(question?.Trim());
        if (redaction.Text.Length == 0) return Done(HelpOutcome.NoGuide, "Type a question about using Pegasus.", [], false, pageName, null);
        if (ObviousOffTopic().IsMatch(redaction.Text)) return Done(HelpOutcome.OffTopic, OffTopicReply, [], redaction.Changed, pageName, null);

        var guides = library.Available().Select(g => library.Text(g.Slug) is { } text ? new HelpGuideText(g.Slug, g.Title, text) : null).OfType<HelpGuideText>().ToList();
        var ranked = HelpGuidePicker.Rank(redaction.Text, guides);
        if (ranked.Count == 0 || !HelpGuidePicker.IsConfident(ranked[0])) return Done(HelpOutcome.NoGuide, NoGuideReply, [], redaction.Changed, pageName, null);

        var chosen = ranked.Take(GuidesPerQuestion).Select(r => r.Guide).ToList();
        HelpModelReply reply;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            reply = await model.AskAsync(new HelpModelRequest(redaction.Text, pageName, chosen), timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // the exception type only: its message could carry request text
            log.LogWarning("Help assistant model call failed ({Error}) on {Page}", ex.GetType().Name, pageName);
            return Done(HelpOutcome.Error, ErrorReply, [], redaction.Changed, pageName, null);
        }

        // layer 3: the answer must name at least one of the guides it was given
        var sources = reply.CitedSlugs.Select(s => chosen.FirstOrDefault(g => g.Slug == s)).OfType<HelpGuideText>().DistinctBy(g => g.Slug)
            .Select(g => new HelpSource(g.Slug, g.Title)).ToList();
        if (sources.Count == 0 || string.IsNullOrWhiteSpace(reply.Text)) return Done(HelpOutcome.NoGuide, NoGuideReply, [], redaction.Changed, pageName, null);

        // the same scrub on the way out, in case a pattern slipped into the answer
        return Done(HelpOutcome.Answered, HelpRedactor.Redact(reply.Text).Text, sources, redaction.Changed, pageName, sources[0].Slug);
    }

    private HelpAnswer Done(HelpOutcome outcome, string text, IReadOnlyList<HelpSource> sources, bool redacted, string page, string? guide)
    {
        // metadata only: never the question or the answer
        log.LogInformation("Help assistant {Outcome} on {Page}, guide {Guide}, redacted {Redacted}", outcome, page, guide ?? "-", redacted);
        return new HelpAnswer(outcome, text, sources, redacted);
    }
}
