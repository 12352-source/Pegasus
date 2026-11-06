using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Payment Terms page: show a loan's terms, start a new term and run the payoff check, then cancel it (nothing is saved).</summary>
    static async Task PaymentTerms(Tour t, IPage page)
    {
        await t.Card("The Payment Terms page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='payment-terms']"), "To get to the Payment Terms page, click Payment Terms in the menu on the left.");
        await page.Locator("h1:has-text('Payment terms')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A loan's payment terms set how much the borrower pays each month, and for how many months.");
        await t.Say("The same terms are also on the Loans page, on its Payment terms tab.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var loan = page.Locator("label:has-text('Loan number') input");
        await t.Point(loan, "To see a loan's terms, type its loan number here...");
        await loan.ClickAsync();
        await t.Type(loan, "00000018");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Show terms" }), "...and click Show terms.");
        var table = page.Locator("table.grid.steps");
        await table.WaitForAsync();
        await t.Pause(1200);

        await t.Point(page.Locator("section.panel p.hint").First, "The note above the table shows the program's minimum payment, its most payments left, and the loan's next due date.");
        await t.Point(table.Locator("thead"), "Each term shows its Status, Expected payment, number of Payments, Effective date, First due date and Disclosure.");
        await t.Point(table.Locator("tbody tr td").First, "Current marks the term the loan's next due date falls in. Pegasus sets the current term, not you.");
        await t.Point(table.Locator("tbody tr td:nth-child(6)").First, "The Disclosure column shows the term's APR, and whether its repayment disclosure is to be sent or sent.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a payment term" }), "To add a term, click Add a payment term.");
        await t.Pause(1000);
        var row = table.Locator("tbody tr").First;
        await t.Point(row, "A New row appears at the top, filled in from the latest term and starting on the loan's next due date.");

        var amount = row.Locator("input[aria-label='Expected payment']");
        var current = decimal.Parse(await amount.InputValueAsync(), System.Globalization.CultureInfo.InvariantCulture);
        await t.Point(amount, "Change the Expected payment, the number of Payments, and the Effective and First due dates. Let's raise the payment...");
        await t.Type(amount, (current + 50).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), replace: true);
        var firstDue = row.Locator("input[aria-label='First payment due']");
        await t.Point(firstDue, "First due must be on day 1 to 28 of the month, and can't be before Effective.");
        var effective = row.Locator("input[aria-label='Effective date']");
        await t.Point(effective, "Effective starts as today, which is after this First due date. So we'll set Effective to the first due date.");
        await effective.FillAsync(await firstDue.InputValueAsync());
        await effective.EvaluateAsync("e => e.blur()");
        await t.Pause(1000);

        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Check", Exact = true }),"Click Check to run the payoff check without saving.");
        var check = page.Locator("section[aria-label='Payoff check']");
        await check.WaitForAsync();
        await t.Pause(800);
        await t.Point(check, "The Payoff check shows, from the next due date, how many payments are left, the last payment and its date, the total of payments, the finance charge and the APR.");
        await t.Point(page.Locator("p.notice:has-text('pay off the loan early')"), "These terms pay off the loan early. That's only a note, not an error: you can still save.");
        await t.Say("If terms don't pay off the loan, a message says what would, such as a higher payment or more payments. Change the term and check again.");

        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }), "If the check is fine, click Add. A repayment disclosure is then sent with the nightly letters.");
        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Cancel" }), "Cancel throws the new row away. We'll cancel this one, so nothing is saved.");
        await t.Pause(1200);

        await t.Point(table.Locator("tbody tr").First, "To change a term, edit the boxes in its row, click Check, then Save. A Replaced term is locked: it's kept only for the record.");
        await t.Say("Saving terms can move the loan's due date. A loan in a billing group must keep the group's due day.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Payment Terms page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
