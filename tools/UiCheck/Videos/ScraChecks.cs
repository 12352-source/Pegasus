using Microsoft.Playwright;

static partial class Video
{
    /// SCRA Checks. Never makes a check or loads a file (nothing is saved); shows the sample check's results when there is one.
    static async Task ScraChecks(Tour t, IPage page)
    {
        await t.Card("The SCRA Checks page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='scra-checks']"), "In the left menu, click SCRA Checks.");
        await page.Locator("section.panel").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("This page asks the Department of Defense which borrowers are on active duty, for the Servicemembers Civil Relief Act.");
        await t.Say("Pegasus makes a request file. You upload it on the DoD's SCRA website, then load the return file it sends back.");
        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var make = page.GetByRole(AriaRole.Button, new() { Name = "Make a request file" });
        if (await make.CountAsync() > 0)
            await t.Point(make, "Make a request file sends every borrower with an active loan, or one paid off in the last year, and asks about their status today.");
        await t.Say("Only borrowers are sent, not cosigners, and each borrower only once, however many loans they have.");

        var rows = page.Locator("section.panel table.grid tbody tr");
        if (await rows.CountAsync() > 0)
        {
            await t.Point(rows.First, "Each check is listed here, with how many people were sent, and how many came back military or with errors.");
            var request = rows.First.GetByRole(AriaRole.Button, new() { Name = "Request file" });
            if (await request.CountAsync() > 0)
                await t.Point(request, "Request file downloads the file to upload on the DMDC website. It holds full SSNs, so delete it from your computer afterwards.");
            else
                await t.Say("Request file downloads the file for DMDC. Once a return is loaded, it can't be downloaded again.");
            var load = rows.First.Locator("label:has-text('Load return file')");
            if (await load.CountAsync() > 0)
                await t.Point(load, "When DMDC's answer is ready, download it from their website and choose it here with Load return file. Then delete it: it holds SSNs too.");
            await t.Click(rows.First.GetByRole(AriaRole.Button, new() { Name = "Results" }), "Click Results to see what came back.");
            await page.Locator("section.panel.wide h2").WaitForAsync();
            await t.Pause(1500);
            await t.Point(page.Locator("section.panel.wide").Nth(1).Locator("table.grid").First, "The summary counts the borrowers sent, and how many came back military, with no record of service, unknown, or with an error.");
            var results = page.Locator("section.panel.wide").Nth(1).Locator("table.grid").Nth(1);
            if (await results.CountAsync() > 0)
            {
                await t.Point(results, "Under it are the borrowers DMDC says are military: on active duty, recently left, or called up, with the dates and DMDC's certificate ID.");
                await t.Say("Began after loan opened says whether the service started after the borrower's first loan opened. SCRA covers service that began after the loan.");
            }
            await t.Point(page.Locator("section.panel.wide").Nth(1).Locator("label:has-text('Show') select"), "Use Show to list the errors, the borrowers not returned yet, or everyone.");
            await t.Point(page.Locator("section.panel.wide").Nth(1).Locator("div.toolbar").First, "Download the results as a PDF, or as a CSV file for Excel. SSNs show the last 4 digits only.");
        }
        else
        {
            await t.Say("Each check is then listed here, with buttons to download its request file, load its return file, and see the results.");
        }

        await t.Box(null);
        await t.Say("Each borrower's latest answer also shows on the People page. A match doesn't start the SCRA benefit: that starts when the servicemember asks.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the SCRA Checks page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
