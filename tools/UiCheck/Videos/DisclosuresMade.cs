using Microsoft.Playwright;

static partial class Video
{
    /// Disclosures made report. Shows the most recent day's disclosures when the sample data has any; otherwise explains the report.
    static async Task DisclosuresMade(Tour t, IPage page)
    {
        await t.Card("The Disclosures Made Report page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Point(page.Locator("nav.sidebar button.nav-toggle:has-text('Reports')"), "Reports are listed in the left menu under Reports. You only see the ones you have permission for.");
        await t.Click(page.Locator("nav.sidebar a[href='reports/disclosures-made']"), "Click Disclosures made.");
        await page.Locator("section.panel").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("This report lists the Loan Repayment Disclosures the nightly run made on one day: for new loans, changed payment terms, and ones staff asked for.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("label:has-text('Disclosure date') input"), "In Disclosure date, choose the day. It starts on the most recent day disclosures were made.");
        await t.Point(page.Locator("form.toolbar label:has-text('Lender') select"), "In Lender, choose a lender, or leave All lenders.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show report", Exact = true }), "Then click Show report.");
        await page.Locator("section.panel.wide h2").WaitForAsync();
        await t.Pause(1500);

        var tables = page.Locator("section.panel.wide table.grid");
        if (await tables.CountAsync() > 0)
        {
            await t.Point(tables.First, "The Summary has a line for each lender and reason: how many disclosures and loans, how many are held, and the amount financed, finance charge and total of payments. Then a total for the day.");
            await t.Point(tables.Nth(1).Locator("tbody").First, "Below it, each disclosure is listed with its document ID, borrower, reason, print status and APR, and its loans underneath with each loan's own figures.");
            await t.Say("A held disclosure shows why it was held. The print status is today's.");
            await t.Say("Click a loan number to see its disclosures on the Repayment Disclosures page, where you can open the PDF or mark it printed or mailed.");
        }
        else
        {
            await t.Say("No disclosures were made on this day. When there are, the Summary has a line for each lender and reason, and each disclosure is listed with its loans underneath.");
        }

        var waiting = page.Locator("section.panel.wide p.hint:has-text('waiting')");
        if (await waiting.CountAsync() > 0)
            await t.Point(waiting, "Disclosures staff asked for that tonight's run hasn't made yet are counted here. Click See them to list them.");

        await t.Point(page.Locator("section.panel.wide div.toolbar"), "These buttons download the whole report as a PDF, or the disclosures as a CSV file for Excel, one row per loan.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Download PDF", Exact = true }), "Click Download PDF to save the report.");
        await t.Pause(1500);

        await t.Box(null);
        await t.Say("Disclosures the run couldn't make aren't on this report: their loans stay waiting and the run tries again each night. To work held ones, search the Repayment Disclosures page for status HELD.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Disclosures Made Report page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
