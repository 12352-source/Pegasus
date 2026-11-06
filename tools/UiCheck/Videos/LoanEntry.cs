using Microsoft.Playwright;

static partial class Video
{
    /// <summary>
    /// Loan Entry: fills in part of the One loan form (no SSN or license is typed), shows the cosigner and reference
    /// buttons, then clears the form without loading anything. The Paste JSON tab is only pointed at.
    /// </summary>
    static async Task LoanEntry(Tour t, IPage page)
    {
        await t.Card("The Loan Entry page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='loan-entry']"), "To key in new loans, click Loan Entry in the menu on the left.");
        await page.Locator("h1:has-text('Loan Entry')").WaitForAsync();
        await page.Locator("label:has-text('Source loan ID') input").WaitForAsync();
        await t.Pause(1200);
        await t.Say("Loan Entry keys in new loans by hand, as if the agency had sent them in its loan file. Each loan gets exactly the same checks.");
        await t.Say("People already on file are matched by SSN, and the loan is recorded as keyed in by you.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        await t.Point(page.Locator("label:has-text('Agency (loan source)') select"), "First pick the agency. The loan is recorded as sent by this agency.");
        await t.Point(page.Locator("label:has-text('Batch label') input"), "Batch label is optional: your own label for the batch log. Leave it blank and Pegasus makes one up.");
        await t.Point(page.Locator("[role=tablist]").First, "There are two ways in: the One loan tab, for keying in a single loan, and Paste JSON, for a whole batch.");

        var loan = page.Locator("fieldset.group:has(legend:text-is('Loan'))");
        var sourceId = loan.Locator("label:has-text('Source loan ID') input");
        await t.Point(sourceId, "Under Loan, type the Source loan ID: the loan's ID at the agency...");
        await sourceId.ClickAsync();
        await t.Type(sourceId, "VIDEO-DEMO-1");

        var lender = loan.Locator("label:has-text('Lender') select");
        await t.Point(lender, "...then pick the Lender...");
        await lender.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await t.Pause(800);
        var program = loan.Locator("label:has-text('Loan program') select");
        await t.Point(program, "...and the Loan program. Only that lender's programs are listed.");
        if (await program.InputValueAsync() == "") await program.SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await t.Pause(800);

        var original = loan.Locator("label:has-text('Original principal') input");
        await t.Point(original, "Fill in the dates, the Original principal...");
        await original.ClickAsync();
        await t.Type(original, "5000");
        var balance = loan.Locator("label:has-text('Principal balance') input");
        await t.Point(balance, "...and the Principal balance.");
        await balance.ClickAsync();
        await t.Type(balance, "5000");
        await t.Point(loan.Locator("label:has-text('Monthly payment')"),
            "Monthly payment and Number of payments are optional. Leave them blank to have them worked out.");
        await t.Point(loan.Locator("p.hint"), "The rate, due date and billing come from the loan program, not from this form.");

        var borrower = page.Locator("fieldset.group:has(legend:text-is('Borrower'))");
        var first = borrower.Locator("label:has-text('First name') input");
        await t.Point(first, "Under Borrower, fill in the name...");
        await first.ClickAsync();
        await t.Type(first, "Video");
        var last = borrower.Locator("label:has-text('Last name') input");
        await last.ClickAsync();
        await t.Type(last, "Example");
        await t.Point(borrower.Locator("label:has-text('SSN') input"),
            "...and the SSN, which is required. The SSN and driver license boxes hide what you type. The hint shows only the last 4.");
        var line1 = borrower.Locator("label:has-text('Address line 1') input");
        await t.Point(line1, "Add one address...");
        await line1.ClickAsync();
        await t.Type(line1, "100 Main St");
        var phone = borrower.Locator("label:has-text('Phone') input").First;
        await t.Point(phone, "...and one phone. You can type it as 512-555-0100, and Pegasus turns it into +15125550100.");
        await phone.ClickAsync();
        await t.Type(phone, "512-555-0100");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a cosigner" }), "To add a cosigner, click Add a cosigner. A cosigner gets the same boxes, and needs an SSN too.");
        await t.Pause(1000);
        var cosigner = page.Locator("fieldset.group:has(legend:text-is('Cosigner'))");
        await t.Click(cosigner.GetByRole(AriaRole.Button, new() { Name = "Remove the cosigner" }), "Remove the cosigner takes it off again.");
        await t.Pause(1000);
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Add a reference" }), "Add a reference adds a reference the same way, up to 3.");

        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Load this loan" }),
            "When everything is filled in, click Load this loan. The result shows the new loan number and borrower account, and the form is cleared.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Clear the form" }), "To start over, click Clear the form. We'll clear this one, so nothing is loaded.");
        await t.Pause(1200);

        var jsonTab = page.GetByRole(AriaRole.Tab, new() { Name = "Paste JSON" });
        await t.Click(jsonTab, "To load a batch from a file, click the Paste JSON tab.");
        await t.Pause(1500);
        await t.Point(page.Locator("label:has-text('Batch JSON') textarea"), "Paste the batch here, in the same format the agency's loan file uses. Up to 500 loans.");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Load this batch" }), "Then click Load this batch. Clear empties the box.");
        await t.Say("The result lists each loan: Loaded, Already on file, or Rejected, with any problems. Rejected means nothing was added.");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Loan Entry page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
