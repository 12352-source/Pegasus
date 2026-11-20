using Microsoft.Playwright;

static partial class Video
{
    /// Bills made report. Shows the most recent day's bills when the sample data has any; otherwise explains the report.
    static async Task BillsMade(Tour t, IPage page)
    {
        await t.Card("The Bills Made Report page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Point(page.Locator("nav.sidebar button.nav-toggle:has-text('Reports')"), "Reports are listed in the left menu under Reports. You only see the ones you have permission for.");
        await t.Click(page.Locator("nav.sidebar a[href='reports/bills-made']"), "Click Bills made.");
        await page.Locator("section.panel").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("This report lists the monthly bills made on one day: by the nightly billing run, or re-made by staff.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("label:has-text('Billed date') input"), "In Billed date, choose the day. It starts on the most recent day bills were made.");
        await t.Point(page.Locator("form.toolbar label:has-text('Lender') select"), "In Lender, choose a lender, or leave All lenders.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show report", Exact = true }), "Then click Show report.");
        await page.Locator("section.panel.wide h2").WaitForAsync();
        await t.Pause(1500);

        var tables = page.Locator("section.panel.wide table.grid");
        if (await tables.CountAsync() > 0)
        {
            await t.Point(tables.First, "The Summary has a line for each lender and bill type, ACH or paper: how many bills and loans, how many are held, and the amounts due. Then a total for the day.");
            await t.Point(tables.Nth(1).Locator("tbody").First, "Below it, each bill is listed with its borrower, type, due date and print status, and the loans on it underneath.");
            await t.Say("A held bill shows why it was held, and a re-made bill shows the bill it replaces. The print status is today's.");
            await t.Say("Click a loan number to see its bills on the Billing Statements page, where you can open the PDF or re-make a bill.");
        }
        else
        {
            await t.Say("No bills were made on this day. When there are, the Summary has a line for each lender and bill type, and each bill is listed with its loans underneath.");
        }

        await t.Point(page.Locator("section.panel.wide div.toolbar"), "These buttons download the whole report as a PDF, or the bills as a CSV file for Excel, one row per loan.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Download PDF", Exact = true }), "Click Download PDF to save the report.");
        await t.Pause(1500);

        await t.Box(null);
        await t.Say("Bills the run couldn't make aren't on this report. To work held bills, search the Billing Statements page for print status HELD.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Bills Made Report page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
