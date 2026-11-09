using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using Sls.Application.Reporting;
using Sls.Domain;
using static Sls.Application.Reporting.CashNonCashPdf;

namespace Sls.Application.Scra;

/// <summary>A SCRA check as a PDF (Q-105; HELMS's SRRETSCRARPT and error report): summary, military matches, then errors.</summary>
public static class ScraCheckPdf
{
    public static byte[] Build(ScraCheckReport report, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var document = new Document();
        document.Info.Title = $"SCRA check {report.Check.ScraCheckId}";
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

        var c = report.Check;
        var title = section.AddParagraph($"SCRA check {c.ScraCheckId} — active duty status on {c.StatusDate:yyyy-MM-dd}");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        Note(section, "A match doesn't start the SCRA benefit: that happens when the servicemember asks (Q-92). SSNs show the last 4 digits only.");

        Heading(section, "Summary");
        var summary = NewTable(section, ("", 8), ("People", 2.5));
        Row("Sent", c.PersonCount);
        Row("Military", report.Count(ScraOutcomes.Military));
        Row("No record of service", report.Count(ScraOutcomes.None));
        Row("Unknown", report.Count(ScraOutcomes.Unknown));
        Row("Error", report.Count(ScraOutcomes.Error));
        Row("Not returned yet", report.NotReturned);
        void Row(string label, int count)
        {
            var row = summary.AddRow();
            Cells(row, label, count.ToString("N0"));
            row.Cells[1].Format.Alignment = ParagraphAlignment.Right;
        }

        People(section, "Military", report.People.Where(p => p.Result.Outcome == ScraOutcomes.Military).ToList());
        People(section, "Errors", report.People.Where(p => p.Result.Outcome == ScraOutcomes.Error).ToList());

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    private static void People(Section section, string heading, List<ScraResultLine> people)
    {
        Heading(section, $"{heading} ({people.Count})");
        if (people.Count == 0)
        {
            Note(section, "None.");
            return;
        }
        var table = NewTable(section, ("Account", 2.2), ("Name", 4.4), ("SSN", 2.1), ("Active / left / call-up", 2.6),
            ("Active duty", 3.8), ("Call-up", 3.8), ("Component", 1.9), ("Certificate", 2.6), ("After loan opened", 1.6));
        foreach (var p in people)
        {
            var r = p.Result;
            Cells(table.AddRow(), p.AccountNumber, p.Name, p.SsnLast4 is { } last4 ? "***-**-" + last4 : "",
                $"{r.ActiveDuty ?? "-"} / {r.LeftActiveDuty ?? "-"} / {r.FutureCallUp ?? "-"}" + (r.ErrorCode is { } e && e != ScraFiles.NoError ? $" (error {e})" : ""),
                Range(r.ActiveDutyStartDate, r.ActiveDutyEndDate), Range(r.CallUpStartDate, r.CallUpEndDate),
                string.Join(" / ", new[] { r.ServiceComponent, r.CallUpServiceComponent }.Where(s => s is not null)), r.CertificateId ?? "",
                p.ServiceBeganAfterLoanOpened switch { true => "Yes", false => "No", null => "" });
        }
    }

    private static string Range(DateOnly? from, DateOnly? to) =>
        from is null && to is null ? "" : $"{from?.ToString("yyyy-MM-dd") ?? "?"} – {to?.ToString("yyyy-MM-dd") ?? ""}";
}
