using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The ACH Exceptions page: each part of the list and what to do with it. Nothing is clicked that saves; a retry is typed but never requested.</summary>
    static async Task AchExceptions(Tour t, IPage page)
    {
        await t.Card("The ACH Exceptions page", "What needs a person, and what to do about it");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='ach-exceptions']"), "To get to the ACH Exceptions page, click ACH Exceptions in the menu on the left.");
        await page.Locator("h2").First.WaitForAsync();
        await t.Pause(1200);
        await t.Say("The ACH jobs do most of their work on their own. This page lists only what needs a person, oldest first.");
        await t.Say("An item leaves the list when it's handled. Type what was done, and click the button.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");
        var aged = page.Locator("p.notice").First;
        if (await aged.CountAsync() > 0)
            await t.Point(aged, "The Days column is how long an item has waited. One that's waited more than two banking days is marked aged. Handle those first.");

        var retries = page.Locator("section.panel:has(h2:text-is('Returned debits that can be retried'))");
        if (await retries.CountAsync() == 0) retries = page.Locator("section.panel:has(h2:has-text('can be retried'))");
        if (await retries.CountAsync() > 0)
        {
            await t.Point(retries.Locator("h2"), "Returned debits that can be retried. The bank returned these for a reason whose return rule says Retry, such as insufficient funds.");
            await t.Say("Pegasus never tries again by itself. A retry goes in only when someone asks for it.");
            await t.Point(retries.Locator("th:text-is('Tries left')"), "Tries left is how many more times this debit may be tried. It's never more than two in all.");
            var why = retries.Locator("input[placeholder='Why try again (optional)']").First;
            if (await why.CountAsync() > 0)
            {
                await t.Point(why, "Optionally, type why you're trying again.");
                await why.ClickAsync();
                await t.Type(why, "Borrower says funds are in the account");
                await t.Point(retries.Locator("button:text-is('Retry in the next file')").First, "Then click Retry in the next file. The retry is for the same amount, goes in the next night's file as its own batch marked RETRY PYMT, and posts as a payment on its day. We won't click it here.");
                await why.FillAsync("");
            }
            var asked = retries.Locator("button:text-is('Cancel the retry')").First;
            if (await asked.CountAsync() > 0)
                await t.Point(asked, "Once a retry is asked for, the row says so. Until the file is built, Cancel the retry changes your mind.");
            var refused = retries.Locator("p.notice").First;
            if (await refused.CountAsync() > 0)
                await t.Point(refused, "A retry is refused if the borrower now owes less than the debit, is no longer on ACH, or it has been more than 180 days. The reason is shown on the row.");
        }

        var returns = page.Locator("section.panel:has(h2:has-text('Returns to look at'))");
        if (await returns.CountAsync() > 0)
        {
            await t.Point(returns.Locator("h2"), "Returns to look at. Either the return rule says a person looks, or Pegasus couldn't match or reverse the return.");
            await t.Say("No matching debit means no debit Pegasus built has that trace number. Amount differs means the bank returned a different amount, and nothing was reversed.");
            await t.Say("Review means the payment was reversed and the borrower was taken off ACH. Contact the borrower, or Compliance, as your procedure says.");
            await t.Point(returns.Locator("button:text-is('Mark handled')").First, "To handle one, type what was done in its box and click Mark handled.");
        }

        var notices = page.Locator("section.panel:has(h2:has-text('Notifications of change'))");
        if (await notices.CountAsync() > 0)
        {
            await t.Point(notices.Locator("h2"), "Notifications of change. The bank went through with these debits, and says the borrower's bank details should change for the next ones.");
            await t.Say("Nothing changes until you apply one. C01 is an incorrect account number, C02 an incorrect routing number, C03 both, and C05 checking or savings.");
            var apply = notices.Locator("button:text-is('Apply')").First;
            if (await apply.CountAsync() > 0)
                await t.Point(apply, "Apply updates the bank details, just as if you had changed them on the Loans or Billing Groups page. The history records it without showing a number in full.");
            await t.Point(notices.Locator("button:text-is('Reject')").First, "For any other change code, Pegasus can't apply it. Update the details by hand if the change is right, type a note, and click Reject. Reject also turns a change down.");
        }

        var unposted = page.Locator("section.panel:has(h2:has-text(\"couldn't be posted\"))");
        if (await unposted.CountAsync() > 0)
            await t.Point(unposted.Locator("h2"), "Debits that couldn't be posted. The bank was sent the debit, but Pegasus couldn't post the payment, for example because the loan was paid another way first. Decide what to do about the money, then mark it handled.");

        var problems = page.Locator("section.panel:has(h2:has-text('Files with a problem'))");
        if (await problems.CountAsync() > 0)
        {
            await t.Point(problems.Locator("h2"), "Files with a problem. A bank file that was refused whole, or a debit file that couldn't be written to the outbound folder.");
            await t.Say("For a refused file, ask the bank to send it again. For a failed write, download the file from ACH Files and give it to the transmissions team. Then mark it handled.");
        }

        await t.Say("Marking an item handled doesn't change any money. A returned payment is already reversed, and a returned debit is never tried again for you.");
        await t.Say("When nothing needs a person, the page says so.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the ACH Exceptions page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
