using Microsoft.Playwright;

static partial class Video
{
    /// Cash / non-cash report. When the sample data has an end-of-day run it shows a report (and its downloads);
    /// otherwise it shows the "hasn't run yet" notice and explains the report. Advices are never marked reviewed.
    static async Task CashNonCash(Tour t, IPage page)
    {
        await t.Card("The Cash / Non-Cash Report page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Point(page.Locator("nav.sidebar button.nav-toggle:has-text('Reports')"), "Reports are listed in the left menu under Reports. You only see the ones you have permission for.");
        await t.Click(page.Locator("nav.sidebar a[href='reports/cash-non-cash']"), "Click Cash / non-cash.");
        await page.Locator("section.panel").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("This is a daily check, one report per lender, that every change to a loan's principal, interest and late fees is explained by a transaction.");
        await t.Say("It lists the day's cash activity, which is payments and reversals, and non-cash activity, like interest and late fees.");
        await t.Say("Anything that doesn't add up is flagged as an advice.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var notice = page.Locator("section.panel p.notice:has-text(\"hasn't run yet\")");
        if (await notice.CountAsync() > 0)
        {
            // no end-of-day run in this copy: explain the report instead of showing one
            await t.Point(notice, "The report comes from the end-of-day job, which runs just after the business day ends. Until it has run once, the page says so, as it does here.");
            await t.Say("The business day ends at the Business day cutoff time, set by an administrator on the Settings page. Anything posted after it counts for the next business day.");
            await t.Box(null);
            await t.Say("Once the job has run, you choose the Business day and the Lender, then click Show report.");
            await t.Say("The Summary starts with the opening balances, then a line for each kind of cash and non-cash activity, then the closing balances.");
            await t.Say("Opening balances plus the day's activity should equal the closing balances. If they don't, the page says so, and the advices explain the difference.");
            await t.Say("An advice should never happen: it means something went wrong. To review one, click its Loan number to open the loan and find out what happened.");
            await t.Say("Then type what caused it in the What caused it box and click Mark reviewed. A note is required, and a reviewed advice can't be changed.");
            await t.Say("Under the summary, Loan detail lists each loan's opening balances, the day's transactions on it, and its closing balances.");
            await t.Say("Use Show to list the loans with cash activity, the loans with advices, or every loan that changed.");
            await t.Say("Above the report are buttons to Download PDF, and to download the Advices, the Transactions or the Loan detail as CSV files for Excel.");
        }
        else
        {
            var day = page.Locator("label:has-text('Business day') select");
            await t.Point(day, "In Business day, choose the day. The newest day is at the top. Days with advices show how many.");
            await t.Point(page.Locator("form.toolbar label:has-text('Lender') select"), "In Lender, choose the lender.");
            await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show report", Exact = true }), "Then click Show report.");
            await page.Locator("section.panel.wide h2").WaitForAsync();
            await t.Pause(1500);
            await t.Point(page.Locator("section.panel.wide h2"), "The heading shows the lender, the business day and the day it's compared with.");
            var status = page.Locator("section.panel.wide > p.notice, section.panel.wide > p.feedback");
            if (await status.CountAsync() > 0)
                await t.Point(status, "At the top you see whether every balance change is explained, or how many advices there are. An advice should never happen.");
            await t.Point(page.Locator("section.panel.wide table.grid").First, "The Summary starts with the opening balances, then a line for each kind of cash and non-cash activity, then the closing balances.");
            await t.Say("Opening balances plus the day's activity should equal the closing balances. If they don't, the page says so, and the advices explain the difference.");
            var advices = page.Locator("table.grid.advices");
            if (await advices.CountAsync() > 0)
                await t.Point(advices, "To review an advice, click its Loan number to find out what happened, type what caused it, and click Mark reviewed.");
            else
                await t.Say("When there are advices, click a Loan number to find out what happened, type what caused it, and click Mark reviewed.");
            var detail = page.Locator("section.panel.wide h3:has-text('Loan detail')");
            if (await detail.CountAsync() > 0)
            {
                await detail.ScrollIntoViewIfNeededAsync();
                await t.Point(page.Locator("section.panel.wide label:has-text('Show') select"),
                    "Loan detail lists loans one by one. Interest is charged on every loan every day, so use Show to choose: loans with cash activity, loans with advices, or every loan that changed.");
                var loans = page.Locator("table.loan-detail");
                if (await loans.CountAsync() > 0)
                {
                    await t.Point(loans.Locator("tbody").First, "Each loan shows its opening balances, each of the day's transactions, and its closing balances. Click the loan number to open the loan.");
                    await t.Say("A loan with an advice is marked advice. The page lists the first 200 loans; the PDF and the CSV have them all.");
                }
                await page.Locator("section.panel.wide h2").ScrollIntoViewIfNeededAsync();
            }
            await t.Point(page.Locator("section.panel.wide div.toolbar").First, "These buttons download the whole report as a PDF, or the Advices, the Transactions or the Loan detail as CSV files for Excel.");
            await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Download PDF", Exact = true }), "Click Download PDF to save the report.");
            await t.Pause(1500);
        }

        await t.Box(null);
        await t.Say("While any advice is open, a warning with a Review them link shows on the Home page. Advices are never deleted.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Cash / Non-Cash Report page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
