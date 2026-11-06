using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Users page. Nothing is saved: a permission is changed, then thrown away by opening the user again.</summary>
    static async Task Users(Tour t, IPage page)
    {
        await t.Card("The Users page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='users']"), "The Users page is for administrators. To get there, click Users under Administration in the menu on the left.");
        await page.Locator("h2:has-text('People with access')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("This is where you decide who can use Pegasus, and what each person can see and change.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("table.grid").First, "People with access lists everyone who has a user. A person needs a user here before they can sign in.");

        await t.Point(page.Locator("label:has-text('Sign-in name') input").First, "To add someone, type their sign-in name. It must match the name they sign in with, and it can't be changed later.");
        await t.Point(page.Locator("label:has-text('Display name') input").First, "Type their display name, such as Jane Smith. If you leave it blank, the sign-in name is used.");
        await t.Point(page.Locator("label.check:has-text('Administrator')").First, "Tick Administrator only if they should manage users, templates and settings.");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Add user" }), "Then click Add user. A new user starts with no access to any field, so give them permissions next.");

        var other = page.Locator("table.grid tbody button.link:has-text('Second admin')");
        await t.Click(other, "To change a user, click their name.");
        await page.Locator("h3:has-text('Field permissions')").WaitForAsync();
        await t.Pause(1500);

        var panel = page.Locator("section.panel.wide");
        await t.Point(panel.Locator("div.form").First, "Here you can change the display name, untick Active to stop them signing in, or change Administrator. Then click Save user.");

        await t.Point(panel.Locator("div.toolbar label:has-text('Template')"), "The quickest way to set permissions is to choose a template here and click Apply template. It replaces the whole grid.");
        await t.Point(panel.GetByRole(AriaRole.Button, new() { Name = "Save permissions" }), "Nothing changes for the user until you click Save permissions. Then it reaches them within a minute.");

        var grid = panel.Locator("div.perm-grid");
        await t.Point(grid.Locator("h4").First, "The grid is grouped by page. Under each page, every kind of record is a row you can open.");
        var record = grid.Locator("details").First;
        await t.Point(record.Locator("summary span.counts"), "The count next to each one shows how many of its fields are U for update, I for view only, and N for no access.");
        await t.Click(record.Locator("summary"), "Click the record name to open its fields.");
        await t.Pause(1000);

        var rows = record.Locator("tbody tr:not(.set-all)");
        var field = rows.Nth(3);
        await t.Point(field, "For each field, pick N, I or U.");
        await t.Click(field.Locator("input[aria-label$='Inquiry (view only)']"), "Let's give this field I, view only.");
        await t.Pause(800);
        await t.Point(record.Locator("tr.set-all"), "To set every field of the record at once, use the buttons on the Set every field to row.");
        await t.Point(rows.Nth(0), "Add new records and Delete records: U lets the user add or delete records of this kind.");
        await t.Point(record.Locator("input[type=radio]:disabled").First, "Greyed-out choices are not available for that field. Those fields can never be changed by staff.");

        await t.Click(other, "We won't click Save permissions. Opening the user again shows their saved permissions, so our change is thrown away.");
        await t.Pause(1500);

        // the signed-in user: the row whose sign-in name is this Windows login
        var me = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var userRows = page.Locator("table.grid tbody tr");
        ILocator? mine = null;
        for (var i = 0; i < await userRows.CountAsync(); i++)
            if (string.Equals((await userRows.Nth(i).Locator("td").Nth(1).InnerTextAsync()).Trim(), me, StringComparison.OrdinalIgnoreCase))
                mine = userRows.Nth(i).Locator("button.link");
        await t.Click(mine ?? throw new InvalidOperationException("No user row for " + me), "When you open yourself, it's different.");
        await page.Locator("p.notice").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("p.notice"), "You can't change your own permissions or untick your own Active or Administrator box. Another administrator has to.");
        await t.Say("Being an administrator doesn't give access to fields. Administrators need field permissions like everyone else.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Users page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
