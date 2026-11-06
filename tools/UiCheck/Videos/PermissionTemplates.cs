using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Permission templates page. Nothing is saved: a new template is filled in but never saved.</summary>
    static async Task PermissionTemplates(Tour t, IPage page)
    {
        await t.Card("The Permission templates page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='permission-templates']"), "This page is for administrators. To get there, click Permission templates under Administration in the menu on the left.");
        await page.Locator("h2:has-text('Templates')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A permission template is a named set of field permissions for a kind of job, such as Call Center Rep or Payment Processor.");
        await t.Say("Instead of setting every field for each new user, you apply a template on the Users page, then adjust a few fields if needed.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("section.panel").First, "The Templates list shows every template. To change one, click its name, make your changes and click Save template.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "New template" }), "To make a new template, click New template.");
        await page.Locator("section.panel.wide").WaitForAsync();
        await t.Pause(1200);

        var name = page.Locator("label:has-text('Name') input").First;
        await t.Point(name, "Type a name. Each template needs its own name.");
        await name.ClickAsync();
        await t.Type(name, "Call Center Rep");
        var description = page.Locator("label:has-text('Description') input").First;
        await t.Point(description, "Optionally, type a description, such as who the template is for.");
        await description.ClickAsync();
        await t.Type(description, "Phone staff who look up borrowers");

        var grid = page.Locator("section.panel.wide div.perm-grid");
        await t.Point(grid.Locator("h4").First, "Then set the fields this kind of user needs. The grid works the same way as on the Users page, grouped by page.");
        var record = grid.Locator("details").First;
        await t.Point(record.Locator("summary span.counts"), "Each kind of record is a row. The count shows how many fields are U for update, I for view only, and N for no access.");
        await t.Click(record.Locator("summary"), "Click the record name to open its fields.");
        await t.Pause(1000);
        await t.Point(record.Locator("tbody tr:not(.set-all)").Nth(3), "For each field, pick N, I or U.");
        await t.Click(record.Locator("tr.set-all button:text-is('I')"), "Or use the Set every field to row. Let's set every field of this record to I, view only.");
        await t.Pause(1000);
        await t.Point(record.Locator("summary span.counts"), "The count changes to match.");
        await t.Point(record.Locator("tbody tr:not(.set-all)").Nth(0), "Add new records and Delete records: U lets the user add or delete records of this kind.");
        await t.Point(record.Locator("input[type=radio]:disabled").First, "Greyed-out choices are fields staff can never change. Set every field to U gives them the most they can have instead.");

        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Save template" }), "Save template keeps it, and it appears in the Templates list. We won't save this one, so it isn't kept.");

        await t.Box(null);
        await t.Say("Applying a template copies it. Changing a template later doesn't change users who already had it applied.");
        await t.Say("To pass a change on, open each user on the Users page, apply the template again and save.");
        await t.Say("Templates can't be deleted on this page, and every change to a template is recorded in the audit history.");

        await t.Say(null);
        await t.Card("That's the Permission templates page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
