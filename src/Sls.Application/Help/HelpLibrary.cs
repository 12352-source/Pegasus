using System.Globalization;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.Extensions.FileProviders;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using Sls.Application.Reporting;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableRow = Markdig.Extensions.Tables.TableRow;
using MdTableCell = Markdig.Extensions.Tables.TableCell;

namespace Sls.Application.Help;

/// <summary>One how-to guide (docs/help/&lt;Slug&gt;.md), e.g. "billing-groups". <paramref name="Group"/> is its heading on the Help page.</summary>
public sealed record HelpGuide(string Slug, string Title, string Group);

/// <summary>
/// The staff how-to guides (docs/05-website-pages.md, "Help"): one Markdown file per page in docs/help, with pictures in
/// docs/help/images. Shown on the Help page, linked from each page's "How to use this page", and downloadable as PDF,
/// one guide or all of them as a handbook. The files are the master copy; they ship with the website.
/// </summary>
public sealed class HelpLibrary(IFileProvider files)
{
    /// <summary>The guides in handbook order. A guide whose file is missing is left out.</summary>
    public static readonly IReadOnlyList<HelpGuide> Catalog =
    [
        new("getting-started", "Getting started", "Start here"),
        new("people", "People", "Borrowers and loans"),
        new("loans", "Loans", "Borrowers and loans"),
        new("payment-terms", "Payment Terms", "Borrowers and loans"),
        new("payments", "Payments", "Borrowers and loans"),
        new("billing-groups", "Billing Groups", "Borrowers and loans"),
        new("billing-statements", "Billing Statements", "Borrowers and loans"),
        new("repayment-disclosures", "Repayment Disclosures", "Borrowers and loans"),
        new("ach-files", "ACH Files", "Borrowers and loans"),
        new("ach-exceptions", "ACH Exceptions", "Borrowers and loans"),
        new("scra-checks", "SCRA Checks", "Borrowers and loans"),
        new("loan-entry", "Loan Entry", "Borrowers and loans"),
        new("forgiveness-query", "Forgiveness Query", "Borrowers and loans"),
        new("forgiveness-batches", "Forgiveness Batches", "Borrowers and loans"),
        new("job-runs", "Job Runs", "Reports"),
        new("job-schedule", "Job Schedule", "Setup"),
        new("nexus-scheduler", "Using NexusOrchestrator as the scheduler", "Setup"),
        new("data-protection", "How Pegasus protects sensitive data", "Setup"),
        new("lenders", "Lenders", "Setup"),
        new("loan-programs", "Loan Programs", "Setup"),
        new("variable-rates", "Variable Rates", "Setup"),
        new("payment-codes", "Payment Codes", "Setup"),
        new("ach-return-rules", "ACH Return Rules", "Setup"),
        new("deferment-types", "Deferment Types", "Setup"),
        new("deferred-loans", "Deferred Loans Report", "Reports"),
        new("bill-messages", "Bill Messages", "Setup"),
        new("bill-templates", "Bill and Letter Templates", "Setup"),
        new("email-templates", "Email Templates", "Setup"),
        new("delinquency-actions", "Delinquency Actions", "Setup"),
        new("call-queue", "Call Queue", "Setup"),
        new("cash-non-cash", "Cash / Non-Cash Report", "Reports"),
        new("bills-made", "Bills Made Report", "Reports"),
        new("disclosures-made", "Disclosures Made Report", "Reports"),
        new("delinquent-loans", "Delinquent Loans Report", "Reports"),
        new("user-activity", "User Activity Reports", "Reports"),
        new("users", "Users", "Administration"),
        new("permission-templates", "Permission Templates", "Administration"),
        new("settings", "Settings", "Administration"),
        new("email-server", "Email Server Settings", "Administration"),
        new("api-clients", "API Clients", "Administration"),
    ];

    /// <summary>Where the website serves the pictures from (wwwroot/help/images).</summary>
    public const string ImageUrlPrefix = "help/images/";

    // Raw HTML in a guide is shown as text, never run (security check, 2026-11-06): the guides are shown inside the signed-in site.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseAutoIdentifiers().DisableHtml().Build();

    /// <summary>A picture from docs/help/images (PNG only), or null.</summary>
    public byte[]? Image(string name)
    {
        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
        var file = files.GetFileInfo("images/" + name);
        if (!file.Exists) return null;
        using var stream = file.CreateReadStream();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Where the website serves the walk-through videos from (docs/help/videos/&lt;slug&gt;.mp4).</summary>
    public const string VideoUrlPrefix = "help/videos/";

    /// <summary>A guide's walk-through video (MP4 only), or null when it has none. Made by tools/UiCheck with sample data only.</summary>
    public IFileInfo? Video(string name)
    {
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
        var file = files.GetFileInfo("videos/" + name);
        return file.Exists ? file : null;
    }

    /// <summary>The address of the guide's video, or null when it has none.</summary>
    public string? VideoUrl(string slug) => Video(slug + ".mp4") is null ? null : VideoUrlPrefix + slug + ".mp4";

    public IReadOnlyList<HelpGuide> Available() => Catalog.Where(g => files.GetFileInfo(g.Slug + ".md").Exists).ToList();

    public HelpGuide? Find(string slug) => Available().FirstOrDefault(g => g.Slug == slug);

    /// <summary>The guide's Markdown text, or null if there is no such guide. Also read by the help assistant.</summary>
    public string? Text(string slug) => Markdown(slug);

    private string? Markdown(string slug)
    {
        var file = files.GetFileInfo(slug + ".md");
        if (!file.Exists) return null;
        using var reader = new StreamReader(file.CreateReadStream());
        return reader.ReadToEnd();
    }

    /// <summary>The guide as HTML for the Help page, with its pictures pointing at the website's copy. Null if there's no such guide.</summary>
    public string? Html(string slug)
    {
        if (Markdown(slug) is not { } text) return null;
        var document = Markdig.Markdown.Parse(text, Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (link.Url is { } url && url.StartsWith("images/", StringComparison.Ordinal)) link.Url = ImageUrlPrefix + url["images/".Length..];
            else if (!SafeLink(link.Url)) link.Url = "#"; // no javascript: or data: links
        }
        using var writer = new StringWriter();
        var renderer = new Markdig.Renderers.HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        return writer.ToString();
    }

    /// <summary>A link a guide may use: a page in the site, an anchor, or an http(s) or mailto address.</summary>
    public static bool SafeLink(string? url) =>
        url is null || !url.Contains(':') || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

    /// <summary>One guide, or every guide (a handbook with a contents page), as a PDF.</summary>
    public byte[] Pdf(IReadOnlyList<HelpGuide> guides, string documentTitle)
    {
        ReportFonts.EnsureRegistered();
        var doc = new Document();
        doc.Info.Title = documentTitle;
        Styles(doc);

        var section = doc.AddSection();
        section.PageSetup.PageFormat = PageFormat.Letter;
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromInch(0.75);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromInch(0.8);
        var footer = section.Footers.Primary.AddParagraph();
        footer.Style = "Footer";
        footer.AddText($"Pegasus · {documentTitle} · {DateTime.Today:MMMM d, yyyy} · page ");
        footer.AddPageField();

        if (guides.Count > 1)
        {
            section.AddParagraph(documentTitle, "Title");
            section.AddParagraph("Contents", "Heading2");
            foreach (var g in guides) section.AddParagraph(g.Title, "Contents");
        }
        var first = true;
        foreach (var guide in guides)
        {
            if (!first || guides.Count > 1) section.AddPageBreak();
            first = false;
            if (Markdown(guide.Slug) is { } text) new PdfWriter(section, files).Write(Markdig.Markdown.Parse(text, Pipeline));
        }

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream);
        return stream.ToArray();
    }

    private static void Styles(Document doc)
    {
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = ReportFonts.Family;
        normal.Font.Size = 10;
        normal.ParagraphFormat.SpaceAfter = 5;
        normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.Multiple;
        normal.ParagraphFormat.LineSpacing = 1.15;

        var title = doc.Styles.AddStyle("Title", StyleNames.Normal);
        title.Font.Size = 22;
        title.Font.Bold = true;
        title.Font.Color = Colors.DarkBlue;
        title.ParagraphFormat.SpaceAfter = 14;
        var h1 = doc.Styles[StyleNames.Heading1]!;
        h1.Font.Size = 18;
        h1.Font.Bold = true;
        h1.Font.Color = Colors.DarkBlue;
        h1.ParagraphFormat.SpaceAfter = 8;
        var h2 = doc.Styles[StyleNames.Heading2]!;
        h2.Font.Size = 13;
        h2.Font.Bold = true;
        h2.Font.Color = Colors.DarkBlue;
        h2.ParagraphFormat.SpaceBefore = 12;
        h2.ParagraphFormat.SpaceAfter = 4;
        h2.ParagraphFormat.KeepWithNext = true;
        var h3 = doc.Styles[StyleNames.Heading3]!;
        h3.Font.Size = 11;
        h3.Font.Bold = true;
        h3.ParagraphFormat.SpaceBefore = 8;
        h3.ParagraphFormat.KeepWithNext = true;
        var contents = doc.Styles.AddStyle("Contents", StyleNames.Normal);
        contents.ParagraphFormat.LeftIndent = Unit.FromCentimeter(0.5);
        contents.ParagraphFormat.SpaceAfter = 2;
        var footer = doc.Styles[StyleNames.Footer]!;
        footer.Font.Size = 8;
        footer.Font.Color = Colors.Gray;
        var code = doc.Styles.AddStyle("Code", StyleNames.Normal);
        code.Font.Name = "Courier New";
        code.Font.Size = 9;
    }

    /// <summary>Turns the guide's Markdown into MigraDoc paragraphs: headings, paragraphs, lists, tables, quotes and pictures.</summary>
    private sealed class PdfWriter(Section section, IFileProvider files)
    {
        private static readonly double ContentWidthCm = 8.5 * 2.54 - 2 * 0.8 * 2.54;

        public void Write(MarkdownDocument document)
        {
            foreach (var block in document) Block(block, 0);
        }

        private void Block(Block block, int depth, string? bullet = null)
        {
            switch (block)
            {
                case HeadingBlock h:
                    var heading = section.AddParagraph();
                    heading.Style = h.Level switch { 1 => StyleNames.Heading1, 2 => StyleNames.Heading2, _ => StyleNames.Heading3 };
                    Inlines(heading, h.Inline);
                    break;
                case ParagraphBlock p when p.Inline?.FirstChild is LinkInline { IsImage: true } image && p.Inline.FirstChild.NextSibling is null:
                    Image(image);
                    break;
                case ParagraphBlock p:
                    var paragraph = section.AddParagraph();
                    Indent(paragraph, depth, bullet);
                    Inlines(paragraph, p.Inline);
                    break;
                case ListBlock list:
                    var number = int.TryParse(list.OrderedStart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) ? start : 1;
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        var marker = list.IsOrdered ? $"{number++}." : "•";
                        var firstChild = true;
                        foreach (var child in item)
                        {
                            Block(child, depth + 1, firstChild ? marker : null);
                            firstChild = false;
                        }
                    }
                    break;
                case QuoteBlock quote:
                    foreach (var child in quote) Block(child, depth + 1);
                    break;
                case MdTable table:
                    Table(table);
                    break;
                case FencedCodeBlock or CodeBlock:
                    var codeBlock = (LeafBlock)block;
                    var code = section.AddParagraph(string.Join("\n", codeBlock.Lines.Lines.Take(codeBlock.Lines.Count).Select(l => l.ToString())), "Code");
                    Indent(code, depth + 1, null);
                    break;
                case ThematicBreakBlock:
                    section.AddParagraph().Format.Borders.Bottom.Width = 0.5;
                    break;
            }
        }

        private static void Indent(Paragraph paragraph, int depth, string? bullet)
        {
            if (depth == 0) return;
            paragraph.Format.LeftIndent = Unit.FromCentimeter(0.6 * depth);
            if (bullet is null) return;
            paragraph.Format.FirstLineIndent = Unit.FromCentimeter(-0.5);
            paragraph.Format.TabStops.AddTabStop(Unit.FromCentimeter(0.6 * depth));
            paragraph.AddText(bullet);
            paragraph.AddTab();
        }

        private void Image(LinkInline image)
        {
            var path = image.Url ?? "";
            var file = files.GetFileInfo(path);
            if (!file.Exists) return; // a picture not captured yet
            using var stream = file.CreateReadStream();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var paragraph = section.AddParagraph();
            paragraph.Format.Alignment = ParagraphAlignment.Center;
            paragraph.Format.SpaceBefore = 4;
            paragraph.Format.SpaceAfter = 10;
            var picture = paragraph.AddImage("base64:" + Convert.ToBase64String(memory.ToArray()));
            picture.Width = Unit.FromCentimeter(ContentWidthCm);
            picture.LockAspectRatio = true;
        }

        private void Table(MdTable md)
        {
            var columns = md.OfType<MdTableRow>().Max(r => r.Count);
            if (columns == 0) return;
            var table = section.AddTable();
            table.Borders.Width = 0.5;
            table.Borders.Color = Colors.LightGray;
            table.Format.Font.Size = 9;
            for (var i = 0; i < columns; i++) table.AddColumn(Unit.FromCentimeter(ContentWidthCm / columns));
            foreach (var mdRow in md.OfType<MdTableRow>())
            {
                var row = table.AddRow();
                row.TopPadding = row.BottomPadding = 2;
                if (mdRow.IsHeader)
                {
                    row.HeadingFormat = true;
                    row.Format.Font.Bold = true;
                    row.Shading.Color = Colors.WhiteSmoke;
                }
                var c = 0;
                foreach (var cell in mdRow.OfType<MdTableCell>())
                {
                    var paragraph = row.Cells[c++].AddParagraph();
                    foreach (var child in cell.OfType<ParagraphBlock>()) Inlines(paragraph, child.Inline);
                }
            }
            section.AddParagraph().Format.SpaceAfter = 4;
        }

        private static void Inlines(Paragraph paragraph, ContainerInline? container, TextFormat format = TextFormat.NotBold)
        {
            for (var inline = container?.FirstChild; inline is not null; inline = inline.NextSibling)
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        paragraph.AddFormattedText(literal.Content.ToString(), format);
                        break;
                    case EmphasisInline emphasis:
                        var style = emphasis.DelimiterCount >= 2 ? TextFormat.Bold : TextFormat.Italic;
                        Inlines(paragraph, emphasis, format == TextFormat.NotBold ? style : format | style);
                        break;
                    case CodeInline code:
                        paragraph.AddFormattedText(code.Content, new Font("Courier New", 9));
                        break;
                    case LinkInline { IsImage: true }:
                        break; // pictures inside text aren't used in the guides
                    case LinkInline link:
                        Inlines(paragraph, link, format);
                        break;
                    case LineBreakInline brk:
                        if (brk.IsHard) paragraph.AddLineBreak(); else paragraph.AddText(" ");
                        break;
                    case HtmlEntityInline entity:
                        paragraph.AddText(entity.Transcoded.ToString());
                        break;
                    case ContainerInline other:
                        Inlines(paragraph, other, format);
                        break;
                }
            }
        }
    }
}
