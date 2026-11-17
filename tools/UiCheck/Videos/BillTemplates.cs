using Microsoft.Playwright;

static partial class Video
{
    /// Bill and letter templates: reads the template list, downloads one, and fills the upload form without choosing a file or uploading.
    static async Task BillTemplates(Tour t, IPage page)
    {
        await t.Card("The Bill and Letter Templates page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='bill-templates']"), "In the left menu, this page is under Correspondence Templates. Click it.");
        await page.Locator("h1:has-text('Bill and letter templates')").WaitForAsync();
        await page.Locator("table.grid").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A template is the PDF form that the monthly bills or the repayment disclosure letters are printed from.");
        await t.Say("It has named boxes, called form fields. Each night Pegasus fills them with the borrower's and loans' figures, then flattens the PDF so it can't be edited.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written guide, including every field name a template can use.");

        await t.Point(page.Locator("table.grid thead").First, "The list shows what each template is used for, its description, file, version, how many fields it has, which lenders use it, and whether it's active.");
        var row = page.Locator("table.grid tbody tr:has(td:text-is('STANDARD'))");
        await t.Point(row, "STANDARD is a monthly bill template. Each lender picks its bill template on the Lenders page, Billing tab. Each loan program picks its disclosure template on the Loan Programs page.");
        await t.Click(row.GetByRole(AriaRole.Button, new() { Name = "Download", Exact = true }), "Click Download to save a copy of the PDF.");
        await t.Pause(1500);
        await t.Point(row.GetByRole(AriaRole.Button, new() { Name = "Switch off", Exact = true }), "Switch off stops a template being used. Lenders using it get no bills or disclosures until they have an active template.");
        await t.Say("To use it again, click Switch on. We'll leave this one on.");

        await t.Point(page.Locator("h2:has-text('Upload a template')"), "To add a template, use Upload a template.");
        await t.Point(page.Locator("div.form.fields select"), "First choose what it's Used for: Monthly bill or Repayment disclosure.");
        var code = page.Locator("div.form.fields input.short");
        await t.Point(code, "Type a Template code that isn't already in the list: up to 20 letters, digits, dashes or underscores. It's saved in capitals.");
        await code.ClickAsync();
        await t.Type(code, "SPRING");
        var description = page.Locator("div.form.fields input.long");
        await t.Point(description, "Optionally type a Description, such as which lenders it's for.");
        await description.ClickAsync();
        await t.Type(description, "Spring bill design");
        await t.Point(page.Locator("div.form.fields input[type=file]"), "Under PDF file, choose the PDF. It can be at most 10 megabytes.");
        await t.Point(page.GetByRole(AriaRole.Button, new() { Name = "Upload", Exact = true }), "Then click Upload. We won't upload one here.");
        await t.Say("After an upload, the page shows how many pages the PDF has, and any optional fields it doesn't have, which will be left blank.");
        await t.Say("A PDF with a field name that isn't in the guide's list is refused, so check the spelling. Capitals and dots matter.");
        await t.Point(code, "To replace a template's PDF, choose the same Used for and type the existing template code, then upload the new PDF.");
        await t.Say("Its version goes up by 1. Bills and disclosures already made keep the PDF they were made from.");

        // leave the form as it was: empty the two boxes we typed in
        await code.FillAsync("");
        await description.FillAsync("");
        await code.EvaluateAsync("e => e.blur()");

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Bill and Letter Templates page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}
