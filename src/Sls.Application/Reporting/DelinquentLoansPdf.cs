using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using static Sls.Application.Reporting.CashNonCashPdf;

namespace Sls.Application.Reporting;

/// <summary>The delinquent loans report as a PDF (docs/09-reports.md, "Delinquent loans"): aging summary, then every loan.</summary>
public static class DelinquentLoansPdf
{
    public static byte[] Build(DelinquentLoansReport report, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var document = new Document();
        document.Info.Title = $"Delinquent loans {report.AsOfLocal:yyyy-MM-dd}";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = ReportFonts.Family;
        normal.Font.Size = 8;

        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.Orientation = Orientation.Landscape;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7;
        footer.AddText($"Pegasus · printed {printedLocal:yyyy-MM-dd HH:mm} {businessZone} · page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();

        var title = section.AddParagraph($"Delinquent loans — {report.AsOfLocal:yyyy-MM-dd HH:mm} {businessZone}");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        Note(section, $"{report.LenderCode ?? "All lenders"} · {(report.LoanTypeCode is null ? "all loan types" : "loan type " + report.LoanTypeCode)} · "
            + $"at least {report.MinimumDays} day{(report.MinimumDays == 1 ? "" : "s")} past due · {(report.MostLateFirst ? "most late first" : "least late first")} · {report.Loans.Count} loans.");
        if (report.Loans.Count == 0)
        {
            Note(section, "No loans are past due.", bold: true);
        }
        else
        {
            Heading(section, "Aging summary");
            var columns = new List<(string, double)> { ("Lender", 4.4) };
            foreach (var name in DelinquentLoansReportService.BucketNames) columns.Add((name + " (loans / past due)", 3.7));
            columns.Add(("Total (loans / past due)", 3.7));
            var aging = NewTable(section, columns.ToArray());
            foreach (var line in report.Aging.Append(report.AgingTotal))
            {
                var row = aging.AddRow();
                row.Format.Font.Bold = line.LenderCode == "";
                Cells(row, line.LenderCode == "" ? "Total" : $"{line.LenderCode} {line.LenderName}",
                    Bucket(line.Buckets[0]), Bucket(line.Buckets[1]), Bucket(line.Buckets[2]), Bucket(line.Buckets[3]), Bucket(line.Buckets[4]), Bucket(line.Total));
                for (var i = 1; i <= 6; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
            }

            Heading(section, "Loans");
            var table = NewTable(section, ("Days", 1.1), ("Borrower", 4.0), ("Loan", 1.9), ("Loan type", 3.0), ("Past due", 1.9), ("Late fees", 1.7), ("Principal", 2.3),
                ("Payment", 1.8), ("Next due", 1.9), ("Method", 1.7), ("Last paid", 1.9), ("Last contact", 3.6));
            foreach (var l in report.Loans)
            {
                var row = table.AddRow();
                Cells(row, l.DaysPastDue.ToString(), $"{l.BorrowerName}\n{l.AccountNumber}", l.LoanNumber, $"{l.LoanTypeCode} {l.LoanTypeName}", Money(l.AmountPastDue), Money(l.LateFeesOwed),
                    Money(l.PrincipalBalance), l.ScheduledPayment is { } s ? Money(s) : "", $"{l.NextPaymentDueDate:yyyy-MM-dd}", DelinquentLoansReportService.MethodName(l.PaymentMethod),
                    l.DateLastPaid is { } p ? $"{p:yyyy-MM-dd}" : "", DelinquentLoansReportService.ContactText(l) + (l.PendingActions > 0 ? $" ({l.PendingActions} waiting)" : ""));
                foreach (var i in new[] { 0, 4, 5, 6, 7 }) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
            }
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    private static string Bucket(AgingBucket b) => b.Loans == 0 ? "–" : $"{b.Loans} / {Money(b.AmountPastDue)}";
}
