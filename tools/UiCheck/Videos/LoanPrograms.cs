using Microsoft.Playwright;

static partial class Video
{
    /// <summary>The Loan Programs page: find and open a program, its Details, Late schedule and History tabs. Nothing is saved.</summary>
    static async Task LoanPrograms(Tour t, IPage page)
    {
        await t.Card("The Loan Programs page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='loan-programs']"), "To get to the Loan Programs page, click Loan Programs in the menu on the left.");
        await page.Locator("h2:has-text('Find a program')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("A loan program sets the terms its loans share, like the lender, interest rate, minimum payment and late fee, plus a late schedule.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var search = page.Locator("label:has-text('Loan type code or name') input");
        await t.Point(search, "To find a program, type part of its loan type code or name here...");
        await search.ClickAsync();
        await t.Type(search, "demo");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await t.Pause(1000);
        await t.Point(page.Locator("table.grid thead").First, "The Rate column shows the rate with its type. For a variable program, it's today's rate from its rate schedule.");
        await t.Click(page.Locator("table.grid tbody button.link:text-is('DEMOVAR')"), "Click the loan type to open it. We'll open the variable-rate demo program.");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Details" }).WaitForAsync();
        await t.Pause(1500);

        await t.Point(page.Locator("[role=tablist]").First, "A program is split across three tabs: Details, Late schedule and History.");
        await t.Point(page.Locator("h3:text-is('Interest rate') + p + div.form"),
            "The rate type is Fixed or Variable. A variable program uses a rate schedule, and the hint shows the rate a loan loaded today would start at.");
        await t.Point(page.Locator("h3:text-is('Repayment') + div.form"),
            "Repayment holds the minimum payment, maximum term, and when ACH debits and bills happen.");
        await t.Point(page.Locator("label:has-text('On-time payment')").First,
            "On-time payment is the share of the scheduled payment that counts as paying a month. At 90, paying at least 90% moves the due date forward.");
        await t.Point(page.Locator("h3:text-is('Late fee') + div.form"),
            "The late fee can be none, a fixed dollar amount, or a percent of the scheduled payment. It's never less than the minimum or more than the maximum.");
        var otherFeeSection = page.Locator("h3:has-text('Returned payment and skip tracing fees')");
        if (await otherFeeSection.CountAsync() > 0)
            await t.Point(otherFeeSection.First,
                "Two more fees can be switched on per program: a returned payment fee, for a payment that bounced, and a skip tracing fee, for the work of finding the borrower. Each is a fixed amount with an optional maximum, and both are off until Compliance confirms they may be charged.");
        await t.Point(page.Locator("h3:text-is('Credit reporting') + div.form"),
            "Tick Report these loans to the credit bureaus if they should be reported, and choose the Metro 2 portfolio type and account type.");

        var minimum = page.Locator("label:has-text('Minimum payment') input").First;
        await t.Point(minimum, "To change something, just type over it. Let's change the minimum payment...");
        await minimum.ClickAsync();
        await minimum.PressAsync("Control+A");
        await t.Type(minimum, "75");
        await t.Point(page.Locator("div.actions"), "Save keeps your changes. Undo changes throws away anything you haven't saved yet. A program that loans use can't be deleted.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Undo changes" }), "We'll click Undo changes, so nothing is saved.");
        await t.Pause(1200);

        await t.Tab("Late schedule", "The Late schedule tab lists what happens at each number of days late: send email, staff call, send letter or charge late fee.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Add a step" }), "To add a step, click Add a step. A new row appears.");
        await t.Pause(800);
        var newRow = page.Locator("table.grid.steps tbody tr:has(button:text-is('Cancel'))");
        await t.Point(newRow, "Type the days late, choose the action and template, tick Active, then click Add on that row. An email or letter without a template shows Needs a template.");
        await t.Click(newRow.Locator("button:text-is('Cancel')"), "Cancel drops a row you haven't added yet. We'll cancel this one.");
        await t.Pause(1000);

        await t.Tab("History", "History shows who changed the program and its late schedule, and when.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "New program" }), "To add a program, click New program.");
        await t.Pause(1200);
        await t.Point(page.Locator("section.panel.wide label:has-text('Loan type code')").First, "Type the code and name and choose the lender. Neither can be changed later. Fill in the rest, then click Add program.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }), "Cancel throws the new program away. We'll cancel this one.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Loan Programs page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }
}

