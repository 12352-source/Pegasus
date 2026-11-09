using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Billing Groups page: find and open a group, its loans, ACH and the move-to-a-new-group form.
    /// Nothing is changed: Move to a new group is answered No and no form is submitted.</summary>
    static async Task BillingGroups(Tour t, IPage page)
    {
        await t.Card("The Billing Groups page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='billing-groups']"), "To get to the Billing Groups page, click Billing Groups in the menu on the left.");
        await page.Locator("h2:has-text('Find a group')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A billing group lets a borrower with several loans pay them all with one payment, and get one bill. Every active loan is put in a group when it is loaded: the first in group 50, then 51, 52 and so on.");
        await t.Say("The group holds one payment method, one bank account and one due day for all its loans.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var name = page.Locator("label:has-text('Borrower name') input");
        await t.Point(page.Locator("form.form.fields").First, "To find a group, type the borrower's account number and the group number, or the start of the borrower's name...");
        await name.ClickAsync();
        await t.Type(name, "Sam");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await page.Locator("table.grid.selectable").WaitForAsync();
        await t.Pause(1000);
        await t.Click(page.Locator("table.grid.selectable tbody a").First, "Click the group's number to open it.");
        var panel = page.Locator("section.panel.wide");
        await panel.WaitForAsync();
        await t.Pause(1500);

        await t.Point(panel.Locator("dl.facts"), "The group's borrower, lender and due day can't be changed. Every loan in the group is due on this day.");
        var loans = panel.Locator("table.grid").First;
        await t.Point(loans, "The Loans table shows what each loan was billed on the group's latest bill, or its scheduled payment before there is a bill, and its Share of a payment. A group payment is split by these shares.");

        var takeOut = loans.GetByRole(AriaRole.Button, new() { Name = "Move to a new group" });
        if (await takeOut.CountAsync() > 0)
        {
            await t.Click(takeOut, "To bill a loan on its own, click Move to a new group...");
            await t.Pause(600);
            await t.Point(loans.GetByRole(AriaRole.Button, new() { Name = "Yes, move it" }), "...then Yes, move it. The loan keeps the payment method and bank account it had.");
            await t.Click(loans.GetByRole(AriaRole.Button, new() { Name = "No", Exact = true }), "We'll click No, so the loan stays where it is.");
            await t.Pause(800);
        }

        var add = panel.Locator("h3:has-text('Add a loan')");
        if (await add.CountAsync() > 0)
        {
            await t.Point(panel.Locator("table.grid:has(th:has-text('Can it join?'))"), "Under Add a loan are the borrower's other active loans with this lender. Click Add, or Move here for a loan in another group, to bring it into this one.");
            await t.Say("If a loan can't join, the Can it join? column says why. Fix that on the loan, then come back and add it.");
        }

        await t.Point(panel.GetByRole(AriaRole.Link, new() { Name = "Post a payment to this group" }), "Post a payment to this group opens the Payments page, where one payment is split across the group's loans.");

        await t.Point(panel.Locator("h3:has-text('ACH')"), "The ACH section shows how the group pays.");
        var routing = panel.Locator("label:has-text('Routing number') input").Last;
        if (await routing.CountAsync() > 0)
        {
            await t.Point(panel.Locator("div.form.fields:has(label:has-text('Routing number'))").Last, "To put the group on ACH, or change its bank account, type the Routing number and Account number here.");
            await t.Point(panel.Locator("div.actions button.primary"), "Then click Sign up for ACH, or Save bank details if it's already on ACH. Every loan in the group goes on ACH with these details.");
        }

        var start = page.Locator("h2:has-text('Move a loan to a new group')");
        if (await start.CountAsync() > 0)
        {
            await t.Point(page.Locator("label:has-text('Loan number') input"), "To bill a loan on its own, type its loan number here, and optionally a Description.");
            await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Move to a new group" }), "Then click Move to a new group. The group takes that loan's borrower, lender, due day, payment method and bank account.");
        }
        await t.Say("A group's loans must all have the same borrower, lender and due day. A group holds at most 16 loans, and a borrower can have groups numbered 50 to 74.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Billing Groups page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
