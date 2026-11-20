using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Payments page: a loan's balances, the post-a-payment form and payment list, then a billing group's split preview.
    /// Nothing is posted or reversed: the Reverse confirmations are answered No.</summary>
    static async Task Payments(Tour t, IPage page)
    {
        await t.Card("The Payments page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='payments']"), "To get to the Payments page, click Payments in the menu on the left.");
        await page.Locator("h1:has-text('Payments')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("The Payments page posts a borrower's payment to a loan, shows the payoff amount, and lists every payment with how it was applied.");
        await t.Say("Payments are never edited or deleted. A wrong one is reversed.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var loan = page.Locator("label:has-text('Loan number') input");
        await t.Point(loan, "To post to a loan, type its loan number here...");
        await loan.ClickAsync();
        await t.Type(loan, "00000018");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show payments" }), "...and click Show payments.");
        await page.Locator("dl.facts").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("dl.facts"), "You see the principal balance, interest accrued, late fees owed and next payment due.");

        var amount = page.Locator("label:has-text('Amount ($)') input");
        await t.Point(amount, "Under Post a payment, type the Amount...");
        await amount.ClickAsync();
        await t.Type(amount, "25.00", replace: true);
        await t.Point(page.Locator("label:has-text('Effective date') input"), "Check the Effective date: the day the payment counts for interest. It starts as today and can't be in the future.");
        await t.Point(page.Locator("label:has-text('Source') select"), "Pick the Source: Check, ACH or Other.");
        var appliedAs = page.Locator("label:has-text('Applied as') select");
        if (await appliedAs.CountAsync() > 0)
            await t.Point(appliedAs, "Leave Applied as on Standard, unless you've been told to use a payment code. Then the hint below says what the code does.");

        var payoff = page.Locator("p.hint:has-text('Payoff on')");
        if (await payoff.CountAsync() > 0)
        {
            await t.Point(payoff, "Payoff on this date is everything owed that day. A payment can't be more than this.");
            await t.Click(payoff.GetByRole(AriaRole.Button, new() { Name = "Use payoff amount" }), "To pay off the loan, click Use payoff amount to put it in the Amount box.");
            await t.Pause(800);
        }
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Post payment" }), "Then you'd click Post payment, and see Payment posted. We won't post this one.");
        await t.Say("For a backdated payment, set the Effective date to the day it should count. Pegasus redoes the interest and any later payments for you.");

        var list = page.Locator("table.grid").Last;
        await t.Point(list.Locator("thead"), "The Payments table lists every payment: how it went to interest, late fee and principal, and how the due date moved.");
        var reverse = list.GetByRole(AriaRole.Button, new() { Name = "Reverse", Exact = true });
        if (await reverse.CountAsync() > 0)
        {
            await t.Click(reverse, "To reverse a wrong payment, click Reverse on its row...");
            await t.Pause(600);
            var why = list.Locator("select[id^='reverse-reason-']");
            if (await why.CountAsync() > 0)
            {
                await t.Point(why, "...then say why: Returned (insufficient funds), when the borrower's payment bounced, Posted by mistake, or Other.");
                await why.First.SelectOptionAsync(new SelectOptionValue { Value = "RETURNED" });
                await t.Pause(900);
                var fee = list.Locator("label:has-text('Charge the returned payment fee')");
                if (await fee.CountAsync() > 0)
                    await t.Point(fee, "With Returned, if the program charges one, tick this to also charge its returned payment fee. It is saved together with the reversal.");
            }
            await t.Point(list.GetByRole(AriaRole.Button, new() { Name = "Yes, reverse" }), "Then click Yes, reverse. The reversed payment stays in the list, crossed out in red and marked REVERSED.");
            await t.Click(list.GetByRole(AriaRole.Button, new() { Name = "No", Exact = true }), "We'll click No, so the payment is kept.");
            await t.Pause(800);
        }
        var piece = list.Locator("td:has-text('Piece of group payment')");
        if (await piece.CountAsync() > 0)
            await t.Point(piece, "A piece of a group payment can't be reversed on its own. Its Reverse it there link opens the group's payments.");

        var groupAccount = page.Locator("label:has-text('Borrower account') input");
        await t.Point(groupAccount, "To post one payment to a whole billing group, type the borrower's account number here...");
        await groupAccount.ClickAsync();
        await t.Type(groupAccount, "0000000018", replace: true);
        var group = page.Locator("label:has-text('Billing group') input");
        await t.Point(group, "...and the group number, which is 50 or higher...");
        await group.ClickAsync();
        await t.Type(group, "51", replace: true);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Post to billing group" }), "...then click Post to billing group.");
        await page.Locator("h2:has-text('Billing group')").WaitForAsync();
        await t.Pause(1200);
        await t.Point(page.Locator("table.grid").First, "You see the group's active loans, with each one's scheduled payment and Share.");

        var groupAmount = page.Locator("label:has-text('Amount ($)') input");
        await t.Point(groupAmount, "Under Post a group payment, type the Amount, and check the Effective date and Source...");
        await groupAmount.ClickAsync();
        await t.Type(groupAmount, "90.00", replace: true);
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show the split" }), "...then click Show the split. This only shows the split; nothing is posted yet.");
        var split = page.Locator("table.grid:has(th:has-text('Piece'))");
        await split.WaitForAsync();
        await t.Pause(1000);
        await t.Point(split, "Each loan's Piece is shown, with how it would go to interest, late fee and principal, and how its due date would move.");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Post group payment" }), "If it's right, you'd click Post group payment. If you change the amount, date or payment code, click Show the split again.");

        var groupList = page.Locator("table.grid:has(th:has-text('Pieces'))");
        if (await groupList.CountAsync() > 0)
        {
            await t.Point(groupList, "Group payments lists the group's past payments and how each was split.");
            var groupReverse = groupList.GetByRole(AriaRole.Button, new() { Name = "Reverse", Exact = true });
            if (await groupReverse.CountAsync() > 0)
            {
                await t.Click(groupReverse, "Reverse, then choose why and click Yes, reverse every piece, takes the payment back off every loan together...");
                await t.Pause(600);
                var groupWhy = groupList.Locator("select[id^='reverse-group-reason-']");
                if (await groupWhy.CountAsync() > 0)
                {
                    await t.Point(groupWhy, "The reason is kept on every loan's piece. With Returned, one returned payment fee can be charged for the whole group payment, on the loan with the biggest piece.");
                    await groupWhy.First.SelectOptionAsync(new SelectOptionValue { Value = "RETURNED" });
                    await t.Pause(900);
                    var groupFee = groupList.Locator("label:has-text('Charge one returned payment fee')");
                    if (await groupFee.CountAsync() > 0)
                        await t.Point(groupFee, "It names the fee and the loan it would go on.");
                }
                await t.Click(groupList.GetByRole(AriaRole.Button, new() { Name = "No", Exact = true }), "...but we'll click No, so it's kept.");
                await t.Pause(800);
            }
        }

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Payments page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
