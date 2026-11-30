using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The ACH Return Rules page: what each choice means, reading a row, and starting a new rule then cancelling it. Nothing is saved.</summary>
    static async Task AchReturnRules(Tour t, IPage page)
    {
        await t.Card("The ACH Return Rules page", "What Pegasus does when the bank returns a debit");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='ach-return-rules']"), "To get to the ACH Return Rules page, click ACH Return Rules in the menu on the left.");
        await page.Locator("table.grid").WaitForAsync();
        await t.Pause(1200);
        await t.Say("When the bank returns an ACH debit, it gives a return code, such as R01 for insufficient funds.");
        await t.Say("This table says what Pegasus does for each code. It's data you keep, not something built into the program.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        await t.Point(page.Locator("p.hint").First, "In every case the payment is reversed, and stays in the history, with the bank's code. The rule decides what happens next.");

        await t.Point(page.Locator("table.grid thead"), "Each row shows the code, what it means, what happens, how many retries, whether the returned payment fee is charged, and whether the rule is active.");
        var r01 = page.Locator("table.grid tbody tr:has(strong:text-is('R01'))");
        if (await r01.CountAsync() > 0)
        {
            await t.Point(r01.Locator("select"), "Retry leaves the borrower on ACH, and the debit may be tried again. Pegasus never retries by itself: staff ask for it on the ACH Exceptions page.");
            await t.Point(r01.Locator("input[type=number]"), "Retries is how many times a debit may be tried again. A debit is never tried more than twice, whatever number is here.");
        }
        await t.Say("Stop ACH takes the loan or billing group off ACH and puts the rate discount back.");
        await t.Say("Review does that too, and also lists the return on the ACH Exceptions page for a person to look at.");
        await t.Say("None only reverses the payment and keeps the record. A code that isn't in the table is treated as Review.");

        var row = page.Locator("table.grid tbody tr").First;
        await t.Point(row.Locator("button:text-is('Save')"), "To change a rule, change its row, then click Save on that row. It applies to returns loaded from then on.");
        await t.Point(row.Locator("button:text-is('Delete')"), "Delete removes a rule. Returns with that code are then treated as a review.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a return rule" }), "To add a rule, click Add a return rule. A new row appears at the top of the table.");
        await t.Pause(1000);
        var added = page.Locator("table.grid tbody tr").First;
        var code = added.Locator("input[aria-label='Return code, like R01']");
        await t.Point(code, "Type the code: R and two digits. Once it's added, the code can't be changed.");
        await code.ClickAsync();
        await t.Type(code, "R12");
        await t.Point(added.Locator("select"), "Choose what happens. For Retry, also enter how many retries, from one to nine.");
        await t.Point(added.Locator("input[type=checkbox]").First, "Tick Charge returned fee if the program's returned payment fee should be charged for this code. It's charged only when the loan's program has that fee switched on.");
        await t.Point(added.Locator("button:text-is('Add')"), "Then click Add on that row to save the rule.");
        await t.Click(added.Locator("button:text-is('Cancel')"), "Cancel drops the new row instead. We'll cancel this one.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the ACH Return Rules page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
