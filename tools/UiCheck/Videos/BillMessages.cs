using Microsoft.Playwright;

static partial class Video
{
    /// Bill Messages: filters the list, opens the sample message and fills a new one, then closes it without adding.
    static async Task BillMessages(Tour t, IPage page)
    {
        await t.Card("The Bill Messages page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='bill-messages']"), "To get to the Bill Messages page, click Bill Messages in the menu on the left.");
        await page.Locator("table.grid").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A bill message is a short notice printed in the Account Messages box of a lender's monthly bills, like an office closure.");
        await t.Say("You choose the lender, optionally one program, and the dates the message prints.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var lender = page.Locator("div.toolbar label:has-text('Lender') select");
        await t.Point(lender, "To find a message, choose a Lender to see only its messages, or leave it on All.");
        await lender.SelectOptionAsync(new SelectOptionValue { Label = "DEMO" });
        await t.Pause(1000);
        var today = page.Locator("div.toolbar label.check:has-text('Printing today') input");
        await t.Click(today, "Tick Printing today to see only the messages whose dates cover today.");
        await t.Pause(1000);
        await t.Point(page.Locator("table.grid thead").First, "The Program column says All for a message that prints on all the lender's programs. A To of a dash means no end date.");

        await t.Click(page.Locator("table.grid tbody button.link").First, "Click the message's Title to open it.");
        await page.Locator("section.panel.wide h2").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel.wide select").Nth(0), "The message belongs to one lender...");
        await t.Point(page.Locator("section.panel.wide select").Nth(1), "...and prints on one of its programs, or on all the lender's programs.");
        await t.Point(page.Locator("section.panel.wide input[type=date]").Nth(0), "From and To are bill dates: the message prints on bills made in that time, not bills due in that time.");
        await t.Say("Bills are made a set number of days before each due date, usually 21, so plan ahead.");
        await t.Point(page.Locator("section.panel.wide input[type=date]").Nth(1), "To stop a message printing, type a To date. Leave To blank to keep printing until you change it.");
        await t.Point(page.Locator("section.panel.wide textarea"), "The Title and the Message are what borrowers read. The message is plain text, up to 1,000 characters.");
        await t.Point(page.Locator("section.panel.wide div.actions"), "Save keeps your changes. Close leaves without saving. Delete removes the message.");
        await t.Say("A message that has already printed on bills can't be deleted, so the record shows what borrowers were sent. Give it an end date instead.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }), "We'll click Close, so nothing changes.");
        await t.Pause(1000);

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a message", Exact = true }), "To add a message, click Add a message.");
        await page.Locator("section.panel.wide h2:has-text('New message')").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel.wide select").Nth(0), "Because we chose a lender in the filter, it's already filled in.");
        await t.Point(page.Locator("section.panel.wide input[type=date]").Nth(0), "From starts as today. It's the first billing date the message prints on.");
        var title = page.Locator("section.panel.wide input.long");
        await t.Point(title, "Type the Title...");
        await title.ClickAsync();
        await t.Type(title, "Office closed");
        var body = page.Locator("section.panel.wide textarea");
        await t.Point(body, "...and the Message.");
        await body.ClickAsync();
        await t.Type(body, "Our office is closed on Friday, November 27.");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Add message", Exact = true }), "Then click Add message. You see \"Message added.\"");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }), "We'll click Close instead, so this message isn't added.");
        await t.Pause(1000);

        await t.Box(null);
        await t.Say("A bill has room for one message. A message for the bill's program wins over one for all the lender's programs, then the newest From date wins.");
        await t.Say("If two messages for the same lender and program cover the same dates, the page shows a notice. Only the newer one prints.");
        await t.Say("Changing a message doesn't change bills already made. To send a corrected bill, re-make it on the Billing Statements page.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Bill Messages page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
