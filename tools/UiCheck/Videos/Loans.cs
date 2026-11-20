using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Loans page: find the sample borrower's loans, open one and walk through every tab. Nothing is saved.</summary>
    static async Task Loans(Tour t, IPage page)
    {
        await t.Card("The Loans page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='loans']"), "To get to the Loans page, click Loans in the menu on the left.");
        await page.Locator("h2:has-text('Find a loan')").WaitForAsync();
        // The nine tabs are wider than the loan panel at this window size; keep the page from sliding sideways
        // when the last tabs are pointed at (recording only, the site is unchanged).
        await page.EvaluateAsync("() => { document.documentElement.style.overflowX = 'clip'; document.body.style.overflowX = 'clip'; }");
        await t.Pause(1200);
        await t.Say("The Loans page shows everything about one loan: its status and rate, balances, people, payment terms, ACH, payments, notes and interest.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var find = page.Locator("section.panel").First;
        var account = find.Locator("label:has-text('Borrower account') input");
        await t.Point(account, "To find a loan, fill in one or more boxes. Let's search by the borrower's account number...");
        await account.ClickAsync();
        await t.Type(account, "0000000018");
        await t.Click(find.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await find.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(1000);
        await t.Click(find.Locator("table.grid tbody a").First, "The results show each loan's program, status, principal and days late. Click a loan number to open it.");
        var rec = page.Locator("section.panel.wide");
        await rec.Locator("[role=tablist]").WaitForAsync();
        await t.Pause(1500);

        await t.Point(rec.Locator("label:has-text('Source agency')"), "Details starts with where the loan came from, its lender and its program. These can't be changed.");
        await t.Point(rec.Locator("h3:has-text('Status')"), "Under Status and Interest rate, you can change the status, its dates, the rate type and the rate.");

        var rateType = rec.Locator("label:has-text('Rate type') select");
        var shown = await rateType.EvaluateAsync<string>("e => e.options[e.selectedIndex].text");
        if (shown == "Fixed")
        {
            await t.Point(rateType, "A Variable loan also needs a rate schedule. Let's switch this one to Variable...");
            await rateType.SelectOptionAsync(new SelectOptionValue { Label = "Variable" });
            await t.Pause(900);
            await t.Point(rec.Locator("label:has-text('Rate schedule') select"), "...and pick its rate schedule here.");
        }
        else
            await t.Point(rec.Locator("label:has-text('Rate schedule') select"), "A Variable loan also needs a rate schedule. Pick it here.");

        await t.Point(rec.Locator("div.actions"), "Save keeps your changes. Undo changes throws away anything you haven't saved yet.");
        await t.Click(rec.GetByRole(AriaRole.Button, new() { Name = "Undo changes" }), "We'll click Undo changes, so nothing is saved.");
        await t.Pause(1200);

        await t.Tab("Balances", "Balances is view only. These change through payments, reversals and the nightly jobs.");

        await t.Tab("People", "People lists the borrower, cosigner and references. Click a name to open the person on the People page.");

        await t.Tab("Payment terms", "Payment terms shows the loan's monthly schedule. The Payment Terms guide explains it.");
        var ask = rec.GetByRole(AriaRole.Button, new() { Name = "Ask for a repayment disclosure" });
        if (await ask.CountAsync() > 0)
            await t.Point(ask, "This button has tonight's letter run make a repayment disclosure. After changing terms you don't need it: saving terms sends one.");

        await t.Tab("ACH", "ACH says whether the loan pays by ACH or is on paper billing.");
        var group = rec.Locator("p.notice:has-text('billing group')");
        if (await group.CountAsync() > 0)
        {
            await t.Point(group, "This loan is in a billing group, so its bank details follow the group. Change them on the Billing Groups page.");
            await t.Say("For a loan that's not in a group, type the routing and account numbers under Sign up for ACH, then click Sign up for ACH.");
        }
        else
        {
            var signUp = rec.Locator("h3:has-text('Sign up for ACH'), h3:has-text('Change bank details')");
            if (await signUp.CountAsync() > 0)
                await t.Point(signUp, "Type the routing and account numbers here, then click Sign up for ACH. Take off ACH puts the loan back on paper billing.");
        }

        await t.Tab("Payments", "Payments shows the 10 most recent payments. The link below opens the Payments page.");
        // Notes, Interest and History are at or past the panel's right edge at this window size, so move to them with the arrow key.
        async Task NextTab(string name, string text)
        {
            await page.Keyboard.PressAsync("ArrowRight");
            await page.GetByRole(AriaRole.Tab, new() { Name = name, Selected = true }).WaitForAsync(new() { State = WaitForSelectorState.Attached });
            await t.Pause(1500);
            await t.Box(rec);
            await t.Say(text);
        }
        await t.Say("You can also move between tabs with the Left and Right arrow keys. Let's press Right.");
        await NextTab("Notes", "Notes shows notes about this loan. They're added on the person's Notes tab, on the People page.");
        await NextTab("Delinquency", "Delinquency shows what the late schedule has done for this loan, and its late fees.");
        var lateFees = rec.Locator("h3:has-text('Late fees')");
        if (await lateFees.CountAsync() > 0)
            await t.Point(lateFees.First, "Each late fee can be waived, in part or in full, with a reason, and a waiver can be undone.");
        var otherFees = rec.Locator("h3:has-text('Returned payment and skip tracing fees')");
        if (await otherFees.CountAsync() > 0)
        {
            await t.Point(otherFees, "Below that are the returned payment and skip tracing fees. They have balances of their own, apart from late fees.");
            var charge = rec.GetByRole(AriaRole.Button, new() { Name = "Charge skip tracing fee" });
            if (await charge.CountAsync() > 0)
                await t.Point(charge.First, "To charge a skip tracing fee, type what was found when looking for the borrower, then click this button. A note is required, and it is refused for an SCRA benefit or an identity theft claim.");
            var feeTable = rec.Locator("table.grid:has(th:has-text('Charged by'))");
            if (await feeTable.CountAsync() > 0)
            {
                await t.Point(feeTable, "Each fee is listed with its amount and what is waived. A returned payment fee comes from reversing a payment as Returned.");
                var undo = feeTable.GetByRole(AriaRole.Button, new() { Name = "Undo" });
                if (await undo.CountAsync() > 0)
                    await t.Point(undo.First, "Under Waive you can waive some or all of a fee with a reason. Each waiver is listed below its fee, with Undo, which makes the fee owed again.");
            }
        }
        await NextTab("Deferment", "Deferment shows the loan's deferments and lets you defer it or end one early.");
        await NextTab("Interest", "Interest shows how each day's interest was worked out: balance times rate, divided by the days in the year.");
        await NextTab("Timeline", "Timeline lists the big events in the loan's life in order: loaded, terms, deferments, fees, letters and late milestones.");
        await NextTab("History", "History shows changes to the loan, its people and its payment terms.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Loans page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
