using Microsoft.Playwright;

static partial class Video
{
    /// <summary>
    /// Billing Statements: find the sample borrower's bill, download its PDF, and show Mark printed and Re-make
    /// without using them (Re-make is answered No), so nothing changes.
    /// </summary>
    static async Task BillingStatements(Tour t, IPage page)
    {
        await t.Card("The Billing Statements page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='billing-statements']"), "To get to the bills, click Billing Statements in the menu on the left.");
        await page.Locator("h1:has-text('Billing statements')").WaitForAsync();
        await page.Locator("label:has-text('Borrower account') input").WaitForAsync();
        await t.Pause(1200);
        await t.Say("This page lists the monthly bills Pegasus has made. Use it to find a bill, open its PDF, and mark bills printed and mailed.");
        await t.Say("Bills are made automatically each night. You don't create them here, and they're never edited or deleted.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        await t.Point(page.Locator("form.form.fields"), "To find a bill, fill in any of these: borrower account, loan number, lender, billed dates or print status.");
        var account = page.Locator("label:has-text('Borrower account') input");
        await t.Point(account, "Let's type the borrower's account number...");
        await account.ClickAsync();
        await t.Type(account, "0000000018");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await page.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(1000);

        var row = page.Locator("table.grid tbody tr").First;
        await t.Point(page.Locator("table.grid"), "The newest bills come first. Each line shows the borrower, the loans on the bill, when it was billed and due, and the total due.");
        var group = row.Locator("a[href^='billing-groups']");
        if (await group.CountAsync() > 0)
            await t.Point(group, "This bill is for a billing group, so it shows group and its number. Click the number to open the Billing Groups page.");
        await t.Point(row.Locator("td").Nth(6), "Type is ACH, for an automatic debit, or Paper, from the payment method on the day the bill was made.");
        await t.Point(row.Locator("td").Nth(8), "Print status READY means the bill is in the print folder, waiting to be printed.");

        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "PDF", Exact = true }), "Click PDF to download the bill. It's exactly what was mailed, or will be, and it can't be changed.");
        await t.Pause(1500);
        // another recording may have marked the bill printed, so the button can say Mark mailed
        await t.Point(row.Locator("button:has-text('Mark ')"),"After printing a bill from the print folder, click Mark printed. Once it's mailed, click Mark mailed.");

        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Re-make", Exact = true }), "If something on a bill was wrong, such as the address, fix it, then click Re-make.");
        await t.Pause(800);
        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Yes, re-make as of today" }),
            "Yes makes a new bill with today's balances, address, message and template. The old bill stays on file, marked REPLACED.");
        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "No", Exact = true }), "We'll click No, so nothing changes.");
        await t.Pause(1000);

        var status = page.Locator("label:has-text('Print status') select");
        await account.FillAsync("");
        await account.EvaluateAsync("e => e.blur()");
        await t.Point(status, "A HELD bill was made, but not put in the print folder. To find them, set Print status to HELD...");
        await status.SelectOptionAsync("HELD");
        await t.Pause(600);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel p.hint").Last, "The reason shows next to the status. Fix it, usually the address on the People page, then re-make the bill. Here there are none.");

        await t.Point(status, "Tip: search by Print status READY to see what still needs printing.");
        await status.SelectOptionAsync("READY");
        await t.Pause(600);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "Click Search.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Billing Statements page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
