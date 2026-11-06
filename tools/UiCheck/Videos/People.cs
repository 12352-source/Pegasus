using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The People page: find the sample borrower and walk through every tab. Nothing is saved.</summary>
    static async Task People(Tour t, IPage page)
    {
        await t.Card("The People page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='people']"), "To get to the People page, click People in the menu on the left.");
        await page.Locator("h2:has-text('Find a person')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("The People page holds everyone on a loan: borrowers, cosigners and references. Each person has one record, however many loans they're on.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var find = page.Locator("section.panel").First;
        var last = find.Locator("label:has-text('Last name') input");
        await t.Point(last, "To find a person, fill in one or more boxes. Names match from the start, so \"Smi\" finds \"Smith\".");
        await last.ClickAsync();
        await t.Type(last, "Smoketest");
        await t.Click(find.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        var rec = page.Locator("section.panel.wide");
        await rec.Locator("[role=tablist]").WaitForAsync();
        await t.Pause(1200);
        await t.Point(rec.Locator("[role=tablist]"), "Only one person matched, so they opened straight away. Their record has six tabs, starting with Details.");
        var first = rec.Locator("label:has-text('First name') input");
        await t.Point(first, "On Details, type over anything you need to change. Fields with a star are required. The account number can't be changed.");
        await t.Type(first, "Samuel", replace: true);

        await t.Point(rec.Locator("fieldset:has(legend:has-text('SSN'))"), "The SSN is masked. Click Reveal to see it; this is recorded in the history. To replace it, type the new one in the box, or tick Remove it.");

        var theft = rec.Locator("label:has-text('Status') select");
        if (await theft.CountAsync() > 0)
        {
            await t.Point(theft, "To record an identity theft claim, set Status to Claimed...");
            await theft.SelectOptionAsync(new SelectOptionValue { Label = "Claimed" });
            await t.Pause(800);
            var claimed = rec.Locator("label:has-text('Claimed on') input");
            if (await claimed.CountAsync() > 0)
                await t.Point(claimed, "...and check Claimed on. When the claim is decided, change Status to Confirmed or Not upheld.");
        }

        await t.Point(rec.Locator("div.actions"), "Save keeps your changes. Undo changes throws away anything you haven't saved yet.");
        await t.Click(rec.GetByRole(AriaRole.Button, new() { Name = "Undo changes" }), "We'll click Undo changes, so nothing is saved.");
        await t.Pause(1200);

        await t.Tab("Addresses", "Addresses holds the person's addresses. Click Add an address to add one. If mail comes back, set Returned mail and Returned on.");

        await t.Tab("Phones", "Phones works the same way: change one and click Save, or click Delete.");
        var addPhone = rec.GetByRole(AriaRole.Button, new() { Name = "Add a phone" });
        if (await addPhone.CountAsync() > 0)
        {
            await t.Click(addPhone, "To add one, click Add a phone...");
            await t.Pause(1000);
            var row = rec.Locator("tr:has(button:text-is('Cancel'))");
            var number = row.Locator("input[type=tel]");
            await number.ClickAsync();
            await t.Type(number, "+15125550100");
            await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Cancel" }), "Type it as a plus sign, then the digits, and click Add. We'll click Cancel instead.");
            await t.Pause(1000);
        }

        await t.Tab("Loans", "Loans lists every loan the person is on, and their role: Borrower, Cosigner or Reference. Click a loan number to open it.");
        var theftLoans = rec.GetByRole(AriaRole.Button, new() { Name = "Save identity theft loans" });
        if (await theftLoans.CountAsync() > 0)
            await t.Point(theftLoans, "For an identity theft claim, tick each loan it covers, then click Save identity theft loans.");

        await t.Tab("Notes", "Notes holds notes about the person, newest first, with who wrote them.");
        var note = rec.Locator("textarea");
        if (await note.CountAsync() > 0)
        {
            await note.ClickAsync();
            await note.PressSequentiallyAsync("Borrower called about the next bill.", new() { Delay = 50 });
            await t.Point(rec.GetByRole(AriaRole.Button, new() { Name = "Add note" }), "Type the note, then click Add note. Notes are permanent: they can't be changed or deleted.");
        }

        await t.Tab("History", "History shows changes to the person, their addresses and phones, and every time someone clicked Reveal.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the People page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
