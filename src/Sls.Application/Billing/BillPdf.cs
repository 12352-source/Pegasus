using PdfSharp.Drawing;
using PdfSharp.Drawing.Layout;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Sls.Application.Reporting;

namespace Sls.Application.Billing;

/// <summary>
/// Fills a staff-made "hot-fielded" PDF (R-14b, R-44): each named form field's box gets its value drawn onto the page,
/// then the form fields are removed, so the result is flat and can't be edited. Drawing the text ourselves (rather than
/// relying on the form's own appearance) lets long values shrink to fit and addresses wrap onto several lines.
/// </summary>
public static class BillPdf
{
    private const double FontSize = 9, MinFontSize = 5.5, Padding = 2;

    /// <summary>The full names of a PDF's form fields, e.g. "Bill.Account.Number". Empty if it has no form.</summary>
    public static List<string> FieldNames(byte[] pdf)
    {
        using var document = Open(pdf, PdfDocumentOpenMode.Import);
        return Widgets(document).Select(w => w.Name).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The number of pages in a PDF.</summary>
    public static int PageCount(byte[] pdf)
    {
        using var document = Open(pdf, PdfDocumentOpenMode.Import);
        return document.PageCount;
    }

    /// <summary>
    /// Fills <paramref name="template"/> once per entry in <paramref name="copies"/>, then puts the pages together: from
    /// each copy, the page numbers listed with it. So a bill with 9–16 loans is copy 1's bill page, copy 2's bill page,
    /// then copy 1's information page.
    /// </summary>
    public static byte[] Fill(byte[] template, IReadOnlyList<(IReadOnlyDictionary<string, string?> Values, IReadOnlyList<int> Pages)> copies)
    {
        ReportFonts.EnsureRegistered();
        var filled = copies.Select(c => FillOne(template, c.Values)).ToList();
        using var output = new PdfDocument();
        var opened = filled.Select(f => Open(f, PdfDocumentOpenMode.Import)).ToList();
        try
        {
            for (var i = 0; i < copies.Count; i++)
                foreach (var page in copies[i].Pages)
                    output.AddPage(opened[i].Pages[page]);
            using var stream = new MemoryStream();
            output.Save(stream);
            return stream.ToArray();
        }
        finally { opened.ForEach(d => d.Dispose()); }
    }

    private static byte[] FillOne(byte[] template, IReadOnlyDictionary<string, string?> values)
    {
        using var document = Open(template, PdfDocumentOpenMode.Modify);
        foreach (var group in Widgets(document).GroupBy(w => w.PageIndex))
        {
            var page = document.Pages[group.Key];
            using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
                foreach (var widget in group)
                    if (values.TryGetValue(widget.Name, out var value) && !string.IsNullOrWhiteSpace(value))
                        Draw(gfx, page, widget, value);

            // The boxes are now plain drawn text: take the form fields off the page.
            if (page.Elements.GetObject("/Annots") is PdfArray annotations)
                foreach (var item in annotations.Elements.ToList())
                    if (Resolve(item) is PdfDictionary a && a.Elements.GetName("/Subtype") == "/Widget")
                        annotations.Elements.Remove(item);
        }
        document.Internals.Catalog.Elements.Remove("/AcroForm");

        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    private static void Draw(XGraphics gfx, PdfPage page, Widget widget, string value)
    {
        // PDF rectangles count up from the bottom of the page; XGraphics counts down from the top.
        var r = widget.Rect;
        var box = new XRect(r.X1 + Padding, page.Height.Point - r.Y2 + Padding, r.Width - 2 * Padding, r.Height - 2 * Padding);
        if (box.Width <= 0 || box.Height <= 0) return;

        if (widget.MultiLine || value.Contains('\n'))
        {
            var size = FontSize;
            XFont font;
            // Shrink until every line fits the box's height (wrapping long lines at the box's width).
            while (true)
            {
                font = new XFont(ReportFonts.Family, size);
                var lines = value.Split('\n').Sum(line => Math.Max(1, (int)Math.Ceiling(gfx.MeasureString(line, font).Width / box.Width)));
                if (lines * font.GetHeight() <= box.Height || size <= MinFontSize) break;
                size -= 0.5;
            }
            new XTextFormatter(gfx).DrawString(value.Replace("\r", ""), font, XBrushes.Black, box, XStringFormats.TopLeft);
            return;
        }

        var single = FontSize;
        var fit = new XFont(ReportFonts.Family, single);
        while (gfx.MeasureString(value, fit).Width > box.Width && single > MinFontSize)
            fit = new XFont(ReportFonts.Family, single -= 0.5);
        // Still too wide at the smallest size: cut it short with "…", so it never runs into the next box.
        if (gfx.MeasureString(value, fit).Width > box.Width)
        {
            while (value.Length > 1 && gfx.MeasureString(value + "…", fit).Width > box.Width) value = value[..^1].TrimEnd();
            value += "…";
        }
        gfx.DrawString(value, fit, XBrushes.Black, box, XStringFormats.CenterLeft);
    }

    private sealed record Widget(string Name, int PageIndex, PdfRectangle Rect, bool MultiLine);

    private const int MaxFieldDepth = 32;

    /// <summary>Every form field box, with its full name (parent names joined with dots) and the page it's on.</summary>
    private static List<Widget> Widgets(PdfDocument document)
    {
        var widgets = new List<Widget>();
        for (var p = 0; p < document.PageCount; p++)
        {
            if (document.Pages[p].Elements.GetObject("/Annots") is not PdfArray annotations) continue;
            foreach (var item in annotations.Elements)
            {
                if (Resolve(item) is not PdfDictionary a || a.Elements.GetName("/Subtype") != "/Widget") continue;
                var names = new List<string>();
                var flags = 0;
                // A crafted PDF could make a field its own parent: stop after 32 levels (real forms use a few).
                var depth = 0;
                for (var d = a; d is not null && depth++ < MaxFieldDepth; d = Resolve(d.Elements["/Parent"]) as PdfDictionary)
                {
                    if (d.Elements.GetString("/T") is { Length: > 0 } t) names.Insert(0, t);
                    if (flags == 0 && d.Elements.ContainsKey("/Ff")) flags = d.Elements.GetInteger("/Ff");
                }
                if (names.Count == 0) continue;
                widgets.Add(new Widget(string.Join('.', names), p, a.Elements.GetRectangle("/Rect"), (flags & 4096) != 0));
            }
        }
        return widgets;
    }

    private static PdfItem? Resolve(PdfItem? item) => item is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : item;

    private static PdfDocument Open(byte[] pdf, PdfDocumentOpenMode mode)
    {
        try { return PdfReader.Open(new MemoryStream(pdf), mode); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new ArgumentException("That file isn't a PDF that can be read.", ex); }
    }
}
