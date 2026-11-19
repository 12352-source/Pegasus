using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using static Sls.Application.Reporting.CashNonCashPdf;

namespace Sls.Application.Reporting;

/// <summary>A user activity report as a PDF (docs/09-reports.md, "Daily user activity reports"): summary by user, then each change.</summary>
public static class UserActivityPdf
{
    /// <summary>The most of a new or deleted record's values the PDF prints; the CSV has them all.</summary>
    private const int MaxValuesLength = 300;

    public static byte[] Build(UserActivityReport report, string businessZone, DateTime printedLocal)
    {
        ReportFonts.EnsureRegistered();
        var title = UserActivityReportService.Title(report.Kind);
        var document = new Document();
        document.Info.Title = $"{title} {report.Day:yyyy-MM-dd}";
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

        var heading = section.AddParagraph($"{title} — business day {report.Day:yyyy-MM-dd}");
        heading.Format.Font.Size = 14;
        heading.Format.Font.Bold = true;
        Note(section, $"From {report.FromLocal:yyyy-MM-dd HH:mm} to {report.ToLocal:yyyy-MM-dd HH:mm} {businessZone}"
            + (report.InProgress ? " (the day isn't over: this is the day so far)" : "") + ". Changes by the nightly jobs and loan loads aren't included. "
            + UserActivityReportService.SortName(report.Sort) + ".");
        if (report.Total == 0) Note(section, "Nothing was changed on this day.", bold: true);
        else if (report.Kind == ActivityReportKind.Financial) Financial(section, report);
        else Audited(section, report);

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    private static void Financial(Section section, UserActivityReport report)
    {
        Heading(section, "Summary by user");
        var summary = NewTable(section, ("User", 7.0), ("Transactions", 2.6), ("Borrowers", 2.4), ("Principal", 3.2), ("Interest", 3.2), ("Late fees", 3.2));
        foreach (var u in report.Users.Append(report.Totals)) SummaryRow(summary, u, bold: u.UserId == 0);

        Heading(section, "Transactions");
        var t = NewTable(section, ("Time", 2.6), ("User", 3.6), ("Borrower", 4.6), ("Loan", 2.0), ("Type", 2.6), ("Source", 1.4), ("Effective", 2.0), ("Principal", 2.3), ("Interest", 2.3), ("Late fees", 2.3));
        foreach (var m in report.Money)
        {
            var row = t.AddRow();
            Cells(row, $"{m.WhenLocal:HH:mm:ss}", m.UserName, $"{m.AccountNumber} {m.BorrowerName}", m.LoanNumber, UserActivityReportService.TypeName(m.TransactionType),
                UserActivityReportService.SourceName(m.Source), $"{m.EffectiveDate:yyyy-MM-dd}", Money(m.Principal), Money(m.Interest), Money(m.LateFees));
            for (var i = 7; i <= 9; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
    }

    private static void SummaryRow(Table table, ActivityUserLine u, bool bold)
    {
        var row = table.AddRow();
        row.Format.Font.Bold = bold;
        Cells(row, u.UserName, u.Changes.ToString(), u.Borrowers.ToString(), Money(u.Principal), Money(u.Interest), Money(u.LateFees));
        for (var i = 1; i <= 5; i++) row.Cells[i].Format.Alignment = ParagraphAlignment.Right;
    }

    private static void Audited(Section section, UserActivityReport report)
    {
        Heading(section, "Summary by user");
        var summary = NewTable(section, ("User", 8.0), ("Changes", 2.6), ("Borrowers", 2.6));
        foreach (var u in report.Users.Append(report.Totals))
        {
            var row = summary.AddRow();
            row.Format.Font.Bold = u.UserId == 0;
            Cells(row, u.UserName, u.Changes.ToString(), u.Borrowers.ToString());
            row.Cells[1].Format.Alignment = row.Cells[2].Format.Alignment = ParagraphAlignment.Right;
        }

        Heading(section, "Changes");
        var table = NewTable(section, ("Time", 2.4), ("User", 3.2), ("Borrower / loan", 4.2), ("Record", 4.6), ("Action", 1.6), ("What changed", 10.4));
        foreach (var c in report.Changes)
        {
            var row = table.AddRow();
            var who = c.AccountNumber is null ? "" : $"{c.AccountNumber} {c.BorrowerName}" + (c.LoanNumber is null ? "" : $" · loan {c.LoanNumber}");
            if (c.AccountNumber is null && c.LoanNumber is not null) who = $"Loan {c.LoanNumber}";
            Cells(row, $"{c.WhenLocal:HH:mm:ss}", c.UserName, who, $"{c.Kind}: {c.Subject}", UserActivityReportService.ActionName(c.Action), WhatChanged(c));
        }
    }

    /// <summary>"Field: old → new" for a change; "Field: value" (cut short) for something added or deleted.</summary>
    public static string WhatChanged(ActivityChange c)
    {
        if (c.Action == Sls.Domain.AuditActions.Update)
            return string.Join("\n", c.Fields.Select(f => $"{f.Field}: {Show(f.OldValue)} → {Show(f.NewValue)}"));
        var text = string.Join("; ", c.Fields.Select(f => $"{f.Field}: {Show(f.NewValue ?? f.OldValue)}"));
        return text.Length > MaxValuesLength ? text[..MaxValuesLength] + "…" : text;
    }

    private static string Show(string? value) => string.IsNullOrEmpty(value) ? "(empty)" : value.Length > 120 ? value[..120] + "…" : value;
}
