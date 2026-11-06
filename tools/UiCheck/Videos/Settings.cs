using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Settings page. Nothing is saved: a new cutoff is typed, then cleared again before leaving.</summary>
    static async Task Settings(Tour t, IPage page)
    {
        await t.Card("The Settings page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='settings']"), "The Settings page is for administrators. To get there, click Settings under Administration in the menu on the left.");
        await page.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("Settings are business decisions that apply to the whole system, such as when the business day ends.");
        await t.Say("A change affects everyone and every loan at once, so agree it with the business before you save.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var row = page.Locator("table.grid tbody tr").First;
        await t.Point(row, "Each row is one setting. Today there's one: Business day cutoff.");
        await t.Point(row.Locator("td").Nth(0), "The Setting column shows its name, with an explanation underneath.");
        await t.Point(row.Locator("td").Nth(2), "Default is the value used when nothing is typed. It shows \"in use\" when the setting is on its default.");
        var value = row.Locator("td").Nth(1).Locator("input");
        await t.Point(value, "The Value box shows the value in use if it's been changed. When it's blank, the default shows greyed out in the box.");

        await t.Point(value, "To change a setting, type the new value. For the cutoff, use a 24-hour time, such as 17:00 for 5 p.m.");
        await value.ClickAsync();
        await t.Type(value, "17:00", replace: true);
        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Save" }), "Then click Save on that row. Each row has its own Save button, and saving one row doesn't save another.");
        await t.Say("If the value isn't allowed, you see why, and nothing is saved.");

        await t.Point(value, "To go back to the default, clear the Value box and click Save. We'll just clear the box, and not save.");
        await value.SelectTextAsync();
        await value.PressAsync("Delete");
        await value.EvaluateAsync("e => e.blur()");
        await t.Pause(800);

        await t.Box(null);
        await t.Say("Each business day starts at the previous day's cutoff and ends at this time. Anything posted after the cutoff counts for the next business day.");
        await t.Say("00:00 means midnight, so the business day is the calendar day.");
        await t.Say("The end-of-day job runs just after the cutoff. It checks the day's balances and makes the Cash / non-cash report.");
        await t.Say("A new cutoff is used from the next time the end-of-day job runs.");
        await t.Say("The business time zone isn't on this page. It's set when the system is installed.");
        await t.Say("Every change to a setting is recorded in the audit history.");

        await t.Say(null);
        await t.Card("That's the Settings page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
