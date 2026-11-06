using Microsoft.Playwright;

static partial class Video
{
    /// <summary>
    /// Getting started: signing in, the Home page, the left menu, Help, "How to use this page", and what works the same
    /// on every record (tabs, field help, Save / Undo changes, Reveal, History). Nothing is saved.
    /// </summary>
    static async Task GettingStarted(Tour t, IPage page)
    {
        await t.Card("Getting started with Pegasus", "Signing in, the menu and help");
        await t.Pause(1000);
        await t.Card(null);

        await t.Say("Pegasus is the website staff use to service scholarship loans: people, loans, payment terms, payments and bills.");
        await t.Say("To start, you need a Pegasus user account. An administrator adds you on the Users page and gives you permissions.");
        await t.Say("To sign in, open the Pegasus web address and sign in with your Nelnet account if asked. On the test copy, there's nothing to type.");
        await t.Point(page.Locator("header.topbar .who"), "Once you're in, your name shows in the top bar. When you sign in with your Nelnet account, a Sign out link is next to it.");

        await t.Point(page.Locator("nav.sidebar"), "Use the menu on the left to move between pages. Home is always at the top.");
        await t.Point(page.Locator("nav.sidebar a[href='people']"), "Below it are the pages you have access to, such as People, Loans, Payment Terms and Payments.");
        var reports = page.Locator("nav.sidebar .nav-section:has-text('Reports')");
        if (await reports.CountAsync() > 0)
            await t.Point(reports, "Reports are under a Reports heading. Administrators also see Administration, with Users, Permission templates, Settings and API clients.");

        await t.Point(page.Locator("ul.page-list"), "The Home page lists every page. Any page you can't open is marked \"no access\".");
        await t.Say("A page is in the menu only if you can see at least one of its fields. If one you need is missing, ask an administrator.");

        await t.Click(page.Locator("nav.sidebar a[href='help']"), "For written how-to guides, click Help in the menu.");
        await page.Locator("ul.help-list").First.WaitForAsync();
        await t.Pause(1200);

        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Download all guides as one PDF" }), "Help lists a guide for each page. Download all guides as one PDF makes a single handbook.");
        await t.Click(page.Locator("ul.help-list a[href='help/people']"), "Click a guide to read it. Let's open the People guide.");
        await page.Locator("article.help-guide").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Download PDF" }), "Download PDF saves or prints the guide you're reading.");

        await t.Click(page.Locator("nav.sidebar a[href='people']"), "Now let's see how a record works. Click People in the menu.");
        await page.Locator("h2:has-text('Find a person')").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("a.page-help"), "Every page has a \"How to use this page\" link next to its title. It opens that page's guide.");

        var find = page.Locator("section.panel").First;
        var last = find.Locator("label:has-text('Last name') input");
        await t.Point(last, "To open a record, search for it first...");
        await last.ClickAsync();
        await t.Type(last, "Smoketest");
        await t.Click(find.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...then click Search.");
        var rec = page.Locator("section.panel.wide");
        await rec.Locator("[role=tablist]").WaitForAsync();
        await t.Pause(1200);
        await t.Point(find.Locator("table.grid"), "Click the record's number in the results to open it. If only one record matches, it opens by itself, as it did here.");

        await t.Point(rec.Locator("[role=tablist]"), "The record opens in tabs, such as Details, Notes and History. Click a tab, or use the Left and Right arrow keys.");

        var tip = rec.Locator(".help-icon");
        if (await tip.CountAsync() > 0)
            await t.Point(tip, "Many fields have a question mark next to their name. Point at it to see what the field is and what's allowed. Press Escape to close it.");
        else
            await t.Say("Many fields have a question mark next to their name. Point at it to see what the field is and what's allowed.");

        await t.Say("Your permissions are set field by field. A field can be hidden, view only and greyed out, or yours to change.");
        await t.Point(rec.Locator("div.actions"), "Change the boxes you're allowed to change, then click Save. To throw away changes you haven't saved, click Undo changes.");
        await t.Say("If something is wrong, nothing is saved, and a red message says what to fix.");


        var ssn = rec.Locator("fieldset:has(legend:has-text('SSN'))");
        if (await ssn.CountAsync() > 0)
            await t.Point(ssn, "SSNs, driver licenses and bank account numbers are masked. Click Reveal to see the full value. Every reveal is recorded with your name and the time.");

        await t.Tab("History", "To see who changed a record, click History. The newest change is at the top, and times are in UTC, not local time.");


        await t.Say(null);
        await t.Box(null);
        await t.Card("That's how to get started", "For more help, click Help in the menu");
        await t.Pause(1500);
    }
}
