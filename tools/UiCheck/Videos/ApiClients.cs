using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The API Clients page. Nothing is saved: a box is ticked and unticked, a new key typed and cleared, a switch-off cancelled.</summary>
    static async Task ApiClients(Tour t, IPage page)
    {
        await t.Card("The API Clients page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='api-clients']"), "The API Clients page is for administrators. To get there, click API clients under Administration in the menu on the left.");
        await page.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("Other systems talk to Pegasus with an API key: an agency's loan system sends new loans, and a borrower web portal can show a loan's payoff and let borrowers change their details.");
        await t.Say("Each key belongs to one agency, and only ever reaches the loans that agency sent, and the people on them.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var row = page.Locator("table.grid tbody tr").First;
        await t.Point(row.Locator("td").Nth(0), "Each row is one key. Name says what it's for.");
        await t.Point(row.Locator("td").Nth(1), "Agency is the agency code it belongs to.");
        await t.Point(row.Locator("td").Nth(2), "Key starts shows the first few characters, so you can tell keys apart. Pegasus never shows a whole key again.");
        await t.Point(row.Locator("td").Nth(3), "Last used is when the other system last called with it.");

        await t.Point(row.Locator("td").Nth(4), "Then four boxes for what the key may do. Load loans: send new loans.");
        await t.Point(row.Locator("td").Nth(5), "View accounts: see a loan's rate, payoff, next payment due and last 10 payments.");
        await t.Point(row.Locator("td").Nth(6), "Update contact: change a person's email, mailing address and phones.");
        await t.Point(row.Locator("td").Nth(7), "Change ACH: sign a loan up for ACH, change its bank account or stop ACH, with the borrower's online consent.");
        await t.Say("Agree what a key may do with the business, and with the other system's team, before you tick it.");

        var box = row.Locator("td").Nth(4).Locator("input");
        await t.Point(box, "To change what a key may do, tick or untick its boxes.");
        await box.ClickAsync();
        await t.Pause(600);
        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Save" }), "Then click Save on that row. It takes effect on the key's next call. We'll put the box back and not save.");
        await box.ClickAsync();
        await t.Pause(600);

        var off = row.GetByRole(AriaRole.Button, new() { Name = "Switch off…" });
        await t.Click(off, "Switch a key off when the system no longer needs it, or if someone may have seen it who shouldn't have. Click Switch off.");
        await t.Pause(600);
        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Yes, switch it off" }), "Pegasus asks you to confirm. Once it's off, calls with that key are refused, and it can't be switched back on.");
        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Keep it" }), "We'll click Keep it instead.");
        await t.Pause(600);

        var name = page.Locator("label:has-text('Name') input");
        await t.Point(name, "To add a key, type a name under Add a key, such as the agency's borrower portal.");
        await t.Type(name, "TXHEF borrower portal");
        var agency = page.Locator("label:has-text('Agency code') input");
        await t.Point(agency, "And the agency code. It must match the code on the loans that agency sends.");
        await t.Type(agency, "TXHEF");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Add key" }), "Then click Add key. The new key shows at the top of the page, only that once. Copy it and pass it on safely, not in a plain email.");
        await t.Say("A new key may only load loans. Tick more on its row and click Save. We'll clear the boxes and not add one.");
        await name.FillAsync("");
        await agency.FillAsync("");
        await agency.EvaluateAsync("e => e.blur()");
        await t.Pause(600);
        await t.Box(null);

        await t.Say("Changes another system makes are saved straight away, and the history shows the key's name as who made them.");
        await t.Say("When an email changes, Pegasus also sends a notice to the old address, so the borrower finds out if it wasn't them.");
        await t.Say("While a person has an identity theft claim that's claimed or confirmed, other systems can't change their details or ACH. Staff still can.");

        await t.Say(null);
        await t.Card("That's the API Clients page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
