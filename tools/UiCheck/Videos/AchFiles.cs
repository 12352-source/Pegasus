using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The ACH Files page: the daily totals, listing files, a debit file's entries, and the by-hand loader. Nothing is saved, downloaded or loaded.</summary>
    static async Task AchFiles(Tour t, IPage page)
    {
        await t.Card("The ACH Files page", "Debit files, bank files and the day's totals");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='ach-files']"), "To get to the ACH Files page, click ACH Files in the menu on the left.");
        await page.Locator("h2").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("Every night Pegasus builds each lender's ACH debit file from the ACH bills. The bank's return files come back and are loaded automatically.");
        await t.Say("This page shows both kinds. Bank account numbers are never shown here.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var totals = page.Locator("section.panel:has(h2:text-is('Daily totals'))");
        await t.Point(totals.Locator("h2"), "Daily totals is for the daily check. One row for each lender and each day debits were due.");
        var table = totals.Locator("table.grid");
        if (await table.CountAsync() > 0)
        {
            await t.Point(table.Locator("th:text-is('Check')"), "Start with Check. OK means every debit that was due is accounted for. Not due yet is a file built for a later day. Needs a look means something isn't right. Open ACH Exceptions and handle what you can.");
            await t.Point(table.Locator("th:text-is('Amount sent')"), "Debits sent and Amount sent are what Pegasus put in the file. Posted is how many became payments. Returned is what the bank sent back.");
            await t.Point(table.Locator("th:text-is('Net expected')"), "Net expected is the amount sent less the amount returned. It's what the bank should settle for the day.");
            var settled = totals.Locator("input[type=number]").First;
            if (await settled.CountAsync() > 0)
            {
                await t.Point(settled, "Pegasus can't read the bank's report, so you type in what the bank settled, in dollars and cents. A day the bank settled nothing is zero. Then click Save.");
                await t.Point(table.Locator("th:text-is('Difference')"), "Difference is what the bank settled less net expected. It should be zero. Anything else makes the day Needs a look.");
            }
        }

        var files = page.Locator("section.panel:has(h2:text-is('Files'))");
        await t.Point(files.Locator("h2"), "Files lists what's been built and loaded. Pick a lender, and whether to show debit files, bank files, or both.");
        await t.Click(files.Locator("button:text-is('Show files')"), "Then click Show files. The newest hundred are listed.");
        await page.Locator("table.grid td button:text-is('Show')").First.WaitForAsync(new() { Timeout = 10000 });
        await t.Pause(800);

        var debit = page.Locator("table.grid tbody tr:has(td:text-is('Debit file built')) button:text-is('Show')").First;
        if (await debit.CountAsync() > 0)
        {
            await t.Click(debit, "Click Show on a debit file's row to see its details below the list.");
            await page.Locator("h3:text-is('Entries')").WaitForAsync(new() { Timeout = 10000 });
            await t.Pause(1000);
            await t.Say("For a debit file, every entry is listed: who is debited, the trace number, the transaction code, the amount, and what became of it.");
            await t.Say("Built means waiting for its date. Posted as a payment means the day came and the payment was posted. Returned by the bank means the payment was reversed.");
            await t.Say("Problem means it couldn't be posted. It's also on the ACH Exceptions page. A debit tried again after a return is marked retry.");
            var download = page.Locator("button:text-is('Download a copy')");
            if (await download.CountAsync() > 0)
                await t.Point(download, "Download a copy gives you the file when you need one. It holds bank account numbers, so keep it safe and delete it when you're done. We won't download one here.");
        }

        var manual = page.Locator("section.panel:has(h2:text-is('Load a bank file by hand'))");
        if (await manual.CountAsync() > 0)
        {
            await t.Point(manual.Locator("h2"), "Load a bank file by hand is only for a file that came another way. Files in the inbound folder are loaded for you.");
            await t.Say("Choose the return or notification of change file, and click Load the file. You see how many returns were reversed, noted, unmatched or for review.");
            await t.Say("A file that was already loaded is recognised, and nothing is applied twice. A file whose totals are wrong is refused whole.");
        }

        await t.Say("A notification of change never changes a payment. It waits on the ACH Exceptions page for someone to apply or reject it.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the ACH Files page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
