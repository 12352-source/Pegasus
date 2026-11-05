using Sls.Application.Billing;

namespace Sls.Application.Tests;

/// <summary>The staff-made Loan Conversion to Repay template in docs/samples (Q-89).</summary>
public class DisclosureTemplateTests
{
    private static byte[] Sample()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "samples", "LoanConversionToRepayTemplate.pdf");
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException("LoanConversionToRepayTemplate.pdf");
    }

    [Fact]
    public void The_sample_has_every_disclosure_field_and_none_else()
    {
        var check = BillTemplateService.Check(Sample(), TemplateUse.RepaymentDisclosure);
        Assert.Empty(check.Unknown);
        Assert.Empty(check.MissingRequired);
        Assert.Empty(check.MissingOptional);
        Assert.Equal(2, check.Pages);
    }

    [Fact]
    public void It_is_not_a_bill_template()
    {
        var check = BillTemplateService.Check(Sample(), TemplateUse.Bill);
        Assert.False(check.Ok);
        Assert.Contains("TILA.APR", check.Unknown);
    }
}
