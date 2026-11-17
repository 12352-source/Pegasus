using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Sls.Application.Reporting;

/// <summary>The cash/non-cash report as a PDF (docs/09-reports.md): summary, then advices, for one lender and day.</summary>
public static class CashNonCashPdf
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static byte[] Build(CashNonCashReport report, string businessZone, DateTime printedLocal) =>
        Build(report, [], LoanDetailView.CashActivity, businessZone, printedLocal);

    /// <param name="loans">The loan detail, from CashNonCashReportService.LoanDetailAsync; only those in <paramref name="view"/> are printed.</param>
    public static byte[] Build(CashNonCashReport report, IReadOnlyList<LoanDetailLine> loans, LoanDetailView view, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var document = new Document();
        document.Info.Title = $"Cash / non-cash {report.Run.BusinessDate:yyyy-MM-dd} {report.LenderCode}";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = ReportFonts.Family;
        normal.Font.Size = 9;

        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.Orientation = Orientation.Landscape;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7;
        footer.AddText($"Pegasus · printed {printedLocal:yyyy-MM-dd HH:mm} {businessZone} · page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();

        var title = section.AddParagraph($"Cash / non-cash report — {report.LenderCode} {report.LenderName}");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        var run = report.Run;
        section.AddParagraph($"Business day {run.BusinessDate:yyyy-MM-dd}"
            + (run.PreviousBusinessDate is { } p ? $", compared with {p:yyyy-MM-dd}" : "")
            + $". Checked {run.CompletedAtUtc:yyyy-MM-dd HH:mm} UTC.");

        if (run.IsBaseline)
            Note(section, "This is the first (baseline) run: it recorded the balances below without checking them. Checking starts with the next business day.");
        else if (report.Advices.Count == 0)
            Note(section, "No advices: every balance change is explained by a transaction.");
        else
            Note(section, $"{report.Advices.Count} advice(s). An advice means something went wrong; review each loan below.", bold: true);

        Heading(section, "Summary");
        var summary = NewTable(section, ("", 7.5), ("Count", 1.6), ("Principal", 3.2), ("Interest", 3.2), ("Late fees", 3.2));
        Row(summary, "Opening balances", null, report.Opening, bold: true);
        foreach (var line in report.Activity)
        {
            var label = (line.IsCash ? "Cash: " : "Non-cash: ") + CashNonCashReportService.TypeName(line.TransactionType)
                + (line.Source is { } s ? $" ({CashNonCashReportService.SourceName(s)})" : "");
            Row(summary, label, line.Count, line.Amounts);
        }
        Row(summary, "Closing balances", null, report.Closing, bold: true);
        if (report.NotAddingUpReason is { } why)
            Note(section, why, bold: true);

        if (report.Advices.Count > 0)
        {
            Heading(section, "Advices");
            var advices = NewTable(section, ("Loan", 2), ("Borrower acct", 2.4), ("Balance", 2), ("Advice", 4.6), ("Balance change", 2.8),
                ("Transactions", 2.8), ("Difference", 2.8), ("Status", 5.2));
            foreach (var a in report.Advices)
            {
                var row = advices.AddRow();
                Cells(row, a.LoanNumber, a.BorrowerAccountNumber ?? "", a.Advice.Balance, CashNonCashReportService.AdviceName(a.Advice.AdviceType),
                    Money(a.Advice.BalanceChange), Money(a.Advice.TransactionTotal), Money(a.Advice.Difference),
                    a.Advice.Status == Sls.Domain.AdviceStatuses.Open ? "OPEN" : $"Reviewed by {a.ReviewedBy}: {a.Advice.ReviewNote}");
                for (var i = 4; i <= 6; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
            }
        }

        if (!run.IsBaseline)
        {
            var shown = loans.Where(l => l.IsIn(view)).ToList();
            Heading(section, $"Loan detail — {CashNonCashReportService.ViewName(view).ToLowerInvariant()}");
            if (shown.Count == 0)
                Note(section, "No loans.");
            else
            {
                var detail = NewTable(section, ("Loan", 2.2), ("Borrower acct", 2.4), ("", 7.4), ("Effective", 2.2), ("Principal", 3.2), ("Interest", 3.2), ("Late fees", 3.2));
                foreach (var l in shown)
                {
                    Line(l.LoanNumber + (l.HasAdvice ? " ADVICE" : ""), l.BorrowerAccountNumber ?? "", "Opening balances", "", l.Opening, bold: true);
                    foreach (var t in l.Transactions)
                        Line("", "", (t.IsCash ? "Cash: " : "Non-cash: ") + CashNonCashReportService.TypeName(t.TransactionType)
                            + (t.IsCash && t.Source is { } s ? $" ({CashNonCashReportService.SourceName(s)})" : ""),
                            t.EffectiveDate.ToString("yyyy-MM-dd", Us), t.Amounts);
                    Line("", "", "Closing balances", "", l.Closing, bold: true);
                }

                void Line(string loan, string account, string label, string effective, BalanceTotals amounts, bool bold = false)
                {
                    var row = detail.AddRow();
                    row.Format.Font.Bold = bold;
                    Cells(row, loan, account, label, effective, Money(amounts.Principal), Interest(amounts.Interest), Money(amounts.LateFee));
                    for (var i = 4; i <= 6; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
                }
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    internal static void Note(Section section, string text, bool bold = false)
    {
        var p = section.AddParagraph(text);
        p.Format.SpaceBefore = Unit.FromPoint(6);
        p.Format.Font.Bold = bold;
    }

    internal static void Heading(Section section, string text)
    {
        var p = section.AddParagraph(text);
        p.Format.Font.Size = 11;
        p.Format.Font.Bold = true;
        p.Format.SpaceBefore = Unit.FromPoint(12);
        p.Format.SpaceAfter = Unit.FromPoint(4);
    }

    internal static Table NewTable(Section section, params (string Header, double WidthCm)[] columns)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        table.Format.SpaceBefore = table.Format.SpaceAfter = Unit.FromPoint(1);
        foreach (var (_, width) in columns) table.AddColumn(Unit.FromCentimeter(width));
        var header = table.AddRow();
        header.HeadingFormat = true; // repeated on each page
        header.Format.Font.Bold = true;
        header.Shading.Color = Colors.LightGray;
        Cells(header, columns.Select(c => c.Header).ToArray());
        return table;
    }

    private static void Row(Table table, string label, int? count, Sls.Application.Reporting.BalanceTotals amounts, bool bold = false)
    {
        var row = table.AddRow();
        row.Format.Font.Bold = bold;
        Cells(row, label, count?.ToString(Us) ?? "", Money(amounts.Principal), Interest(amounts.Interest), Money(amounts.LateFee));
        for (var i = 1; i <= 4; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
    }

    internal static void Cells(Row row, params string[] values)
    {
        for (var i = 0; i < values.Length; i++) row.Cells[i].AddParagraph(values[i]);
    }

    internal static string Money(decimal value) => value.ToString("#,##0.00;-#,##0.00", Us);

    private static string Interest(decimal value) => Money(value);
}

/// <summary>
/// Fonts for the PDFs. PDFsharp 6.1 doesn't look for installed fonts itself: this uses Arial on Windows, or
/// Liberation Sans (the same measurements, free licence) on Linux servers such as AWS containers.
/// </summary>
internal sealed class ReportFonts : IFontResolver
{
    public const string Family = "Arial";
    private static readonly object Gate = new();
    private static bool _registered;

    private static readonly Dictionary<string, string[]> Files = new()
    {
        ["Arial#"] = ["arial.ttf", "LiberationSans-Regular.ttf"],
        ["Arial#b"] = ["arialbd.ttf", "LiberationSans-Bold.ttf"],
        ["Arial#i"] = ["ariali.ttf", "LiberationSans-Italic.ttf"],
        ["Arial#bi"] = ["arialbi.ttf", "LiberationSans-BoldItalic.ttf"],
    };

    private static readonly string[] Folders =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
        "/usr/share/fonts/truetype/liberation", "/usr/share/fonts/liberation-sans", "/usr/share/fonts/truetype/liberation2",
    ];

    public static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (_registered) return;
            GlobalFontSettings.FontResolver ??= new ReportFonts();
            _registered = true;
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new($"Arial#{(bold ? "b" : "")}{(italic ? "i" : "")}"); // every family is drawn as Arial

    public byte[]? GetFont(string faceName)
    {
        foreach (var file in Files[faceName])
            foreach (var folder in Folders.Where(f => !string.IsNullOrEmpty(f)))
            {
                var path = Path.Combine(folder, file);
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
        throw new InvalidOperationException($"No font file for {faceName} was found. Install Arial or Liberation Sans on the server.");
    }
}
