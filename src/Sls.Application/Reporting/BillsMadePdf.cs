using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using static Sls.Application.Reporting.CashNonCashPdf;

namespace Sls.Application.Reporting;

/// <summary>The bills made report as a PDF (docs/09-reports.md, "Bills made"): summary, then each bill with its loans.</summary>
public static class BillsMadePdf
{
    public static byte[] Build(BillsMadeReport report, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var document = new Document();
        document.Info.Title = $"Bills made {report.BilledDate:yyyy-MM-dd} {report.LenderCode ?? "all lenders"}";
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

        var title = section.AddParagraph($"Bills made {report.BilledDate:yyyy-MM-dd} — {report.LenderCode ?? "all lenders"}");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        Note(section, report.Bills.Count == 0
            ? "No bills were made on this day."
            : "Print statuses are as of when this was printed: a bill may have been printed, mailed or re-made since.");

        Heading(section, "Summary");
        var summary = NewTable(section, ("Lender", 6.4), ("Type", 1.6), ("Bills", 1.6), ("Loans", 1.6), ("Held", 1.6),
            ("Past due", 2.8), ("Current due", 2.8), ("Late fees", 2.8), ("Total due", 2.8));
        foreach (var s in report.Summary) SummaryRow(s.LenderCode + " " + s.LenderName, BillsMadeReportService.TypeName(s.BillType), s);
        SummaryRow("Total", "", report.Total, bold: true);

        void SummaryRow(string lender, string type, BillsMadeSummaryLine s, bool bold = false)
        {
            var row = summary.AddRow();
            row.Format.Font.Bold = bold;
            Cells(row, lender, type, s.Bills.ToString(), s.Loans.ToString(), s.Held.ToString(),
                Money(s.Amounts.PastDue), Money(s.Amounts.CurrentDue), Money(s.Amounts.LateFees), Money(s.Amounts.TotalDue));
            for (var i = 2; i <= 8; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }

        if (report.Bills.Count > 0)
        {
            Heading(section, "Bills");
            var bills = NewTable(section, ("Bill", 1.6), ("Lender", 1.8), ("Borrower", 5.2), ("Type", 1.3), ("Due", 2.0), ("Loan", 2.0),
                ("Installment", 2.2), ("Past due", 2.2), ("Current due", 2.2), ("Late fees", 2.0), ("Total due", 2.2));
            foreach (var b in report.Bills)
            {
                var head = bills.AddRow();
                head.Format.Font.Bold = true;
                var who = $"{b.AccountNumber} {b.BorrowerName}" + (b.BillingGroupId is { } g ? $" · group {g}" : "");
                Cells(head, b.BillingStatementId.ToString(), b.LenderCode, who, BillsMadeReportService.TypeName(b.BillType), $"{b.DueDate:yyyy-MM-dd}",
                    "All", "", Money(b.Amounts.PastDue), Money(b.Amounts.CurrentDue), Money(b.Amounts.LateFees), Money(b.Amounts.TotalDue));
                Right(head);
                var status = b.PrintStatus + (b.HeldReason is { } why ? ": " + why : "")
                    + (b.ReplacesBillingStatementId is { } old ? $" · re-made, replaces bill {old}" : "");
                foreach (var (l, i) in b.Loans.Select((l, i) => (l, i)))
                {
                    var row = bills.AddRow();
                    Cells(row, "", "", i == 0 ? status : "", "", "", l.LoanNumber, Money(l.Installment),
                        Money(l.Amounts.PastDue), Money(l.Amounts.CurrentDue), Money(l.Amounts.LateFees), Money(l.Amounts.TotalDue));
                    Right(row);
                }
            }

            static void Right(Row row)
            {
                for (var i = 6; i <= 10; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }
}
