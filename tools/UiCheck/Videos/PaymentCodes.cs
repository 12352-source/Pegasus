using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Payment Codes page: what each column means, and starting a new code then cancelling it. Nothing is saved.</summary>
    static async Task PaymentCodes(Tour t, IPage page)
    {
        await t.Card("The Payment Codes page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='payment-codes']"), "To get to the Payment Codes page, click Payment Codes in the menu on the left.");
        await page.Locator("table.grid").WaitForAsync();
        await t.Pause(1200);
        await t.Say("Payment codes are the choices staff pick from when posting a payment.");
        await t.Say("Each code decides where the money goes, and whether the payment moves the loan's due date.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("p.hint").First, "A payment posted without a code is applied the standard way: interest, then late fees, then principal. And it moves the due date.");

        await t.Point(page.Locator("table.grid thead"), "Each row shows the code, its description, what it's applied to, whether it moves the due date, and whether it's active.");
        var prin = page.Locator("table.grid tbody tr:has(strong:text-is('PRIN'))");
        if (await prin.CountAsync() > 0)
            await t.Point(prin, "For example, PRIN puts the whole payment toward principal, and doesn't move the due date. That suits an extra principal payment.");
        await t.Say("A Principal only, Interest only or Late fees only payment can't be more than that balance. Posting one that is, is refused.");

        var row = page.Locator("table.grid tbody tr").First;
        await t.Point(row.Locator("input[aria-label='Description']"), "To change a code, change its description, Moves due date or Active right in its row...");
        await t.Point(row.Locator("button:text-is('Save')"), "...then click Save on that row. The change applies to payments posted from then on.");
        await t.Point(row.Locator("input[aria-label='Active']"), "To stop a code being used, untick Active and click Save. Only active codes can be chosen when posting a payment.");
        await t.Point(row.Locator("button:text-is('Delete')"), "Delete only works for a code no payments have been posted with. For one that's been used, untick Active instead.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a payment code" }), "To add a code, click Add a payment code. A new row appears at the top of the table.");
        await t.Pause(1000);
        var added = page.Locator("table.grid tbody tr").First;
        var code = added.Locator("input[aria-label='Code']");
        await t.Point(code, "Type the code. Use letters, digits, dashes and underscores only. Letters are saved as capitals.");
        await code.ClickAsync();
        await t.Type(code, "DEMO-X");
        var description = added.Locator("input[aria-label='Description']");
        await t.Point(description, "Type a description that tells staff when to use it.");
        await description.ClickAsync();
        await t.Type(description, "Example only");
        await t.Point(added.Locator("select[aria-label='Applied to']"), "Choose what it's applied to. Plan carefully: once it's added, the code and Applied to can't be changed.");
        await t.Point(added.Locator("input[aria-label='Moves due date']"), "Untick Moves due date if a payment with this code shouldn't count toward the next due date. Leave Active ticked.");
        await t.Point(added.Locator("button:text-is('Add')"), "Then click Add on that row to save the code.");
        await t.Click(added.Locator("button:text-is('Cancel')"), "Cancel drops the new row instead. We'll cancel this one.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Payment Codes page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
