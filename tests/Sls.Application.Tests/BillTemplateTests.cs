using Sls.Application.Billing;

namespace Sls.Application.Tests;

/// <summary>The staff-made sample bill templates in docs/samples (Q-97, Q-98).</summary>
public class BillTemplateTests
{
    private static byte[] Sample(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "samples", name);
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException(name);
    }

    [Fact]
    public void The_final_template_has_only_bill_fields_including_the_page_numbers()
    {
        var check = BillTemplateService.Check(Sample("InstallmentBillTemplate_Final.pdf"));
        Assert.Empty(check.Unknown);
        Assert.Empty(check.MissingRequired);
        Assert.DoesNotContain("Bill.Statement.PageNumber", check.MissingOptional);
        Assert.DoesNotContain("Bill.Statement.PageNumber.Page2", check.MissingOptional);
        Assert.Equal(2, check.Pages);
    }

    [Fact]
    public void A_bill_of_9_to_16_loans_is_the_bill_page_twice_then_the_information_page()
    {
        var template = Sample("InstallmentBillTemplate_Final.pdf");
        IReadOnlyDictionary<string, string?> first = new Dictionary<string, string?> { ["Bill.Statement.PageNumber"] = "PAGE 1 OF 3", ["Bill.Statement.PageNumber.Page2"] = "PAGE 3 OF 3" };
        IReadOnlyDictionary<string, string?> second = new Dictionary<string, string?> { ["Bill.Statement.PageNumber"] = "PAGE 2 OF 3" };
        var pdf = BillPdf.Fill(template, [(first, [0]), (second, [0]), (first, [1])]);
        Assert.Equal(3, BillPdf.PageCount(pdf));
        Assert.Empty(BillPdf.FieldNames(pdf)); // flattened
    }
}
