using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Variable Rates page: find a rate schedule, read its lines, show a rate change, then undo it. Nothing is saved.</summary>
    static async Task VariableRates(Tour t, IPage page)
    {
        await t.Card("The Variable Rates page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='variable-rates']"), "To get to the Variable Rates page, click Variable Rates in the menu on the left.");
        await page.Locator("h2:has-text('Find a rate schedule')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A rate schedule is the list of interest rates a variable-rate loan program uses, each with the dates it applies.");
        await t.Say("Variable-rate loans are charged interest each day at the schedule's rate for that day, so this is where you record a rate change.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var search = page.Locator("label:has-text('Label') input").First;
        await t.Point(search, "To find a schedule, type part of its label here...");
        await search.ClickAsync();
        await t.Type(search, "demo");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await t.Pause(1000);
        await t.Point(page.Locator("table.grid thead").First, "The list shows each schedule's current rate, how many entries it has, and how many loans use it.");
        await t.Click(page.Locator("table.grid tbody button.link").First, "Click the label to open the schedule.");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Details" }).WaitForAsync();
        await t.Pause(1500);

        await t.Point(page.Locator("[role=tablist]").First, "A schedule has two tabs: Details and History.");
        await t.Point(page.Locator("label:has-text('Schedule ID')").First, "The Schedule ID is what variable-rate loans in the loan file refer to. Give it to whoever sends the loan files if they ask.");
        var entries = page.Locator("table.grid.entries");
        await t.Point(entries, "Each line is a rate with its start and end dates. Lines must run back to back, with no gaps or overlaps.");
        await t.Say("Only the last line can be left without an end date. Keep it open-ended, because loans need a rate for every day.");

        // Show how to change the rate going forward, then undo it.
        var lastEnd = entries.Locator("tbody tr").Last.Locator("input[type=date]").Nth(1);
        await t.Point(lastEnd, "To change the rate going forward, type an end date in the current line: the last day the old rate applies...");
        // a date box types segment by segment from wherever it's clicked, so set the whole date at once
        await lastEnd.FillAsync("2026-12-31");
        await lastEnd.EvaluateAsync("e => e.blur()");
        await t.Pause(800);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }), "...then click Add an entry. The new line starts the next day and copies the old rate.");
        await t.Pause(1000);
        var newRate = entries.Locator("tbody tr").Last.Locator("input[type=number]");
        await t.Point(newRate, "Type the new annual rate, and leave its end date blank.");
        await newRate.ClickAsync();
        await newRate.PressAsync("Control+A");
        await t.Type(newRate, "5.25");
        await t.Point(page.Locator("div.actions"), "Save keeps both changes together, so there's never a gap. Undo changes throws away anything you haven't saved yet.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Undo changes" }), "We'll click Undo changes, so nothing is saved.");
        await t.Pause(1200);
        await t.Say("Remember: unlike a fixed rate, a schedule change reaches existing loans, for every day that hasn't been charged yet.");

        await t.Tab("History", "History shows who changed the schedule and its rates, and when.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "New schedule" }), "To add a schedule, click New schedule.");
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel.wide label:has-text('Label')").First, "Type a label that says what the rate is, add its rate entries, then click Add schedule.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }), "Cancel throws the new schedule away. We'll cancel this one.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Variable Rates page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
