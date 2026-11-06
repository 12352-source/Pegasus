using Microsoft.Playwright;

static partial class Video
{
    /// <summary>
    /// Repayment Disclosures: find the sample borrower's two disclosures (one READY, one REQUESTED), download the
    /// READY one's PDF, and point at Mark printed without using it, so nothing changes.
    /// </summary>
    static async Task RepaymentDisclosures(Tour t, IPage page)
    {
        await t.Card("The Repayment Disclosures page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='repayment-disclosures']"), "To get to the disclosures, click Repayment Disclosures in the menu on the left.");
        await page.Locator("h1:has-text('Repayment disclosures')").WaitForAsync();
        await page.Locator("label:has-text('Borrower account') input").WaitForAsync();
        await t.Pause(1200);
        await t.Say("This page lists the Loan Repayment Disclosure letters Pegasus has made. Each tells the borrower what they owe, the rate and APR, and the repayment schedule.");
        await t.Say("Disclosures are made automatically each night: when loans are added, when payment terms change, or when staff ask for one on the Loans page.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        await t.Point(page.Locator("form.form.fields"), "To find a disclosure, fill in any of these: borrower account, loan number, lender, the dates it was made, or status.");
        var account = page.Locator("label:has-text('Borrower account') input");
        await t.Point(account, "Let's type the borrower's account number...");
        await account.ClickAsync();
        await t.Type(account, "0000000018");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await page.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(1000);

        // the made one may be READY, PRINTED or MAILED by now (other recordings share the data), so don't count on READY
        var ready = page.Locator("table.grid tbody tr:not(:has-text('REQUESTED'))").First;
        var requested = page.Locator("table.grid tbody tr:has-text('REQUESTED')").First;
        var made = (await ready.Locator("td").Nth(8).InnerTextAsync()).Trim();
        await t.Point(page.Locator("table.grid"), "The newest come first. Each line shows the document number, the borrower, the loans it covers, the amount financed and the APR.");
        await t.Point(ready.Locator("td").Nth(4), "Reason says why it was made: New loans, Changed terms or Staff request.");
        await t.Point(requested.Locator("td").Nth(8), "REQUESTED means someone asked for one. Tonight's run makes it, so it has no PDF yet.");
        await t.Point(ready.Locator("td").Nth(8), made.StartsWith("READY")
            ? "READY means it was made and put in the print folder."
            : "READY means it was made and put in the print folder. This one is " + made + " already.");

        await t.Click(ready.GetByRole(AriaRole.Button, new() { Name = "PDF", Exact = true }), "Click PDF to download it. It's exactly what was mailed, or will be, and it can't be changed.");
        await t.Pause(1500);
        var mark = ready.Locator("button:has-text('Mark ')");
        await t.Point(await mark.CountAsync() > 0 ? mark : ready.Locator("td").Nth(8),
            "After printing it from the print folder, click Mark printed. Once it's mailed, click Mark mailed.");

        var status = page.Locator("label:has-text('Status') select");
        await account.FillAsync("");
        await account.EvaluateAsync("e => e.blur()");
        await t.Point(status, "A HELD disclosure was made, but not put in the print folder. To find them, set Status to HELD...");
        await status.SelectOptionAsync("HELD");
        await t.Pause(600);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel p.hint").Last, "The reason shows next to the status. Here there are none.");
        await t.Say("To fix one, correct the reason, usually the address on the People page. Then, on the Loans page's Payment terms tab, click Ask for a repayment disclosure.");

        await t.Point(status, "Tip: search by Status READY to see what still needs printing.");
        await status.SelectOptionAsync("READY");
        await t.Pause(600);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "Click Search.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Repayment Disclosures page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
