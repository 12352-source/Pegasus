using Microsoft.Extensions.FileProviders;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using Sls.Application.Billing;
using Sls.Application.Help;

namespace Sls.Application.Tests;

/// <summary>The fixes from the security check of 2026-11-06.</summary>
public class SecurityHardeningTests
{
    [Fact]
    public void A_print_file_stays_inside_the_print_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sls-print-test");
        Assert.Equal(Path.Combine(folder, "2026-11-06_DEMO_0000000018_1.pdf"), PrintFiles.PathIn(folder, "2026-11-06_DEMO_0000000018_1.pdf"));
        Assert.Throws<IOException>(() => PrintFiles.PathIn(folder, @"2026-11-06_..\..\x_0000000018_1.pdf"));
        Assert.Throws<IOException>(() => PrintFiles.PathIn(folder, "2026-11-06_A/B_0000000018_1.pdf"));
    }

    [Fact]
    public void A_guide_shows_raw_html_as_text_and_drops_script_links()
    {
        var dir = Directory.CreateTempSubdirectory("sls-help-test");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "bad.md"),
                "# Bad\n\n<script>alert(1)</script>\n\n<img src=x onerror=alert(1)>\n\n[click](javascript:alert(1)) [ok](https://www.example.org) [page](help/lenders)\n");
            var html = new HelpLibrary(new PhysicalFileProvider(dir.FullName)).Html("bad")!;
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("<img", html);
            Assert.DoesNotContain("javascript:", html);
            Assert.Contains("href=\"https://www.example.org\"", html);
            Assert.Contains("href=\"help/lenders\"", html);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void A_form_field_that_is_its_own_parent_doesnt_hang_the_template_check()
    {
        using var document = new PdfDocument();
        var page = document.AddPage();
        var field = new PdfDictionary(document);
        document.Internals.AddObject(field);
        field.Elements["/Type"] = new PdfName("/Annot");
        field.Elements["/Subtype"] = new PdfName("/Widget");
        field.Elements["/T"] = new PdfString("Loop");
        field.Elements["/Rect"] = new PdfArray(document, new PdfInteger(0), new PdfInteger(0), new PdfInteger(10), new PdfInteger(10));
        field.Elements["/Parent"] = field.Reference; // the field is its own parent
        var annotations = new PdfArray(document);
        annotations.Elements.Add(field.Reference!);
        page.Elements["/Annots"] = annotations;
        using var stream = new MemoryStream();
        document.Save(stream);

        var check = Task.Run(() => BillPdf.FieldNames(stream.ToArray()));
        Assert.True(check.Wait(TimeSpan.FromSeconds(10)), "the field-name lookup didn't finish");
    }
}
