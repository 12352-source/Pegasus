using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using static Sls.Application.Reporting.CashNonCashPdf;

namespace Sls.Application.Reporting;

/// <summary>The disclosures made report as a PDF (docs/09-reports.md, "Disclosures made"): summary, then each disclosure with its loans.</summary>
public static class DisclosuresMadePdf
{
    public static byte[] Build(DisclosuresMadeReport report, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var document = new Document();
        document.Info.Title = $"Disclosures made {report.DisclosureDate:yyyy-MM-dd} {report.LenderCode ?? "all lenders"}";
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

        var title = section.AddParagraph($"Repayment disclosures made {report.DisclosureDate:yyyy-MM-dd} — {report.LenderCode ?? "all lenders"}");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        Note(section, report.Disclosures.Count == 0
            ? "No repayment disclosures were made on this day."
            : "Print statuses are as of when this was printed: a disclosure may have been printed or mailed since.");
        if (report.StillRequested > 0)
            Note(section, $"{report.StillRequested} disclosure(s) asked for by staff are waiting for the next nightly run.");

        Heading(section, "Summary");
        var summary = NewTable(section, ("Lender", 6.8), ("Reason", 2.8), ("Disclosures", 2.0), ("Loans", 1.6), ("Held", 1.6),
            ("Amount financed", 3.2), ("Finance charge", 3.2), ("Total of payments", 3.2));
        foreach (var s in report.Summary) SummaryRow(s.LenderCode + " " + s.LenderName, DisclosuresMadeReportService.ReasonName(s.Reason), s);
        SummaryRow("Total", "", report.Total, bold: true);

        void SummaryRow(string lender, string reason, DisclosuresMadeSummaryLine s, bool bold = false)
        {
            var row = summary.AddRow();
            row.Format.Font.Bold = bold;
            Cells(row, lender, reason, s.Disclosures.ToString(), s.Loans.ToString(), s.Held.ToString(),
                Money(s.Amounts.AmountFinanced), Money(s.Amounts.FinanceCharge), Money(s.Amounts.TotalOfPayments));
            for (var i = 2; i <= 7; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }

        if (report.Disclosures.Count > 0)
        {
            Heading(section, "Disclosures");
            var table = NewTable(section, ("Document", 2.2), ("Borrower", 4.6), ("Reason", 2.0), ("Loan", 2.0), ("Rate", 1.6), ("Principal", 2.2),
                ("Interest, fees", 2.0), ("APR", 1.6), ("Amount financed", 2.2), ("Finance charge", 2.2), ("Total of payments", 2.2));
            foreach (var d in report.Disclosures)
            {
                var head = table.AddRow();
                head.Format.Font.Bold = true;
                var who = $"{d.AccountNumber} {d.BorrowerName}" + (d.BillingGroupId is { } g ? $" · group {g}" : "");
                Cells(head, d.DocumentId, who, DisclosuresMadeReportService.ReasonName(d.Reason), "All", "",
                    Money(d.Loans.Sum(l => l.PrincipalBalance)), Money(d.Loans.Sum(l => l.InterestAndFees)), DisclosuresMadeReportService.Apr(d.AnnualPercentageRate),
                    Money(d.Amounts.AmountFinanced), Money(d.Amounts.FinanceCharge), Money(d.Amounts.TotalOfPayments));
                Right(head);
                var status = $"{d.LenderCode} · {d.Status}" + (d.HeldReason is { } why ? ": " + why : "")
                    + (d.NumberOfPayments is { } n && d.FirstPaymentDate is { } first ? $" · {n} payments from {first:yyyy-MM-dd}" : "");
                foreach (var (l, i) in d.Loans.Select((l, i) => (l, i)))
                {
                    var row = table.AddRow();
                    Cells(row, "", i == 0 ? status : "", "", l.LoanNumber, DisclosuresMadeReportService.Rate(l.InterestRate), Money(l.PrincipalBalance),
                        Money(l.InterestAndFees), DisclosuresMadeReportService.Apr(l.AnnualPercentageRate),
                        Money(l.Amounts.AmountFinanced), Money(l.Amounts.FinanceCharge), Money(l.Amounts.TotalOfPayments));
                    Right(row);
                }
            }

            static void Right(Row row)
            {
                for (var i = 4; i <= 10; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }
}
