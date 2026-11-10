using Microsoft.Playwright;

static partial class Video
{
    /// <summary>
    /// The product overview, a short "why keep building this" video for decision makers: what Pegasus does from the day a loan
    /// arrives to the monthly bill, the safeguards built in, and what's next. Recorded with `video overview`; it is not a Help guide,
    /// so set SMOKE_VIDEOS to docs/videos to keep it apart from the guide videos. Only built features are shown or claimed;
    /// the closing cards list the rest as "next". Nothing is saved. Keep it near four minutes: one idea per caption.
    /// </summary>
    static async Task Overview(Tour t, IPage page)
    {
        // A menu link, with a caption about the page rather than about clicking.
        async Task Go(string href, string text, string ready)
        {
            // Click without a caption (Say(null) just clears it), so the narration plays over the page it describes, not the one being left.
            await t.Click(page.Locator($"nav.sidebar a[href='{href}']"), null!);
            await page.Locator(ready).First.WaitForAsync(new() { Timeout = 30000 });
            await t.Pause(1000);
            await t.Say(text);
        }
        // A tab, opened without announcing the click, so the caption can say what matters.
        async Task Tab(string name, string text)
        {
            var tab = page.GetByRole(AriaRole.Tab, new() { Name = name });
            await tab.ClickAsync();
            await t.Pause(1500);
            await t.Box(page.Locator("section.panel.wide"));
            await tab.EvaluateAsync("e => __tour.aim(e)");
            await t.Say(text);
        }

        // The intro is title cards, so the Home page (which lists pages not built yet) is never shown.
        await t.Card("Pegasus", "Scholarship loan servicing, built in-house");
        await t.Card("The job", "When a scholarship becomes a loan, someone must service it for years: interest, payments, bills, letters, and a record of everything.");
        await t.Card("The answer", "Pegasus");
        await t.Pause(400);
        await t.Card(null);

        // Loans arrive on their own
        await Go("loan-entry", "Loans arrive from the agencies through a secure API. Pegasus checks each one, guards against duplicates, and matches people it already knows. Staff can also key in a loan or paste a batch, through the same checks.", "label:has-text('Source loan ID') input");
        await Go("api-clients", "Each agency has its own key, with switches for what it may do: load loans, look up accounts, update contact details, or sign a borrower up for ACH. A borrower portal can be built on top without touching the database.", "table.grid tbody tr");

        // People and loans
        await Go("people", "Every borrower, cosigner and reference is kept once, with addresses, phones and notes.", "h2:has-text('Find a person')");
        var find = page.Locator("section.panel").First;
        var last = find.Locator("label:has-text('Last name') input");
        await last.ClickAsync();
        await t.Type(last, "Smoketest");
        await t.Click(find.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "Search by name, account number, date of birth, or even a Social Security number.");
        var rec = page.Locator("section.panel.wide");
        await rec.Locator("[role=tablist]").WaitForAsync();
        await t.Pause(1200);
        var ssn = rec.Locator("fieldset:has(legend:has-text('SSN'))");
        if (await ssn.CountAsync() > 0)
            await t.Point(ssn, "Social Security numbers, driver licenses and bank accounts are encrypted and masked. Each time someone reveals one, it's recorded with their name and the time.");
        await Tab("History", "And every change to every record is kept: who changed what, from what, to what, and when.");

        await Go("loans", "Each loan shows its status, balances, rate, people, payment schedule, payments and daily interest.", "h2:has-text('Find a loan')");
        var lfind = page.Locator("section.panel").First;
        var account = lfind.Locator("label:has-text('Borrower account') input");
        await account.ClickAsync();
        await t.Type(account, "0000000018");
        await lfind.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        await lfind.Locator("table.grid tbody tr").First.WaitForAsync();
        await t.Pause(800);
        await lfind.Locator("table.grid tbody a").First.ClickAsync();
        await page.Locator("section.panel.wide [role=tablist]").WaitForAsync();
        await t.Pause(1500);
        await Tab("Balances", "Balances are never typed in. They change only through payments and the nightly jobs, so every dollar can be explained.");
        await Tab("Payment terms", "The payment schedule is checked before it's saved. If it wouldn't pay the loan off, Pegasus says what payment would, and every change of terms sends the borrower a new disclosure.");

        // The math
        await Go("payments", "Payments are applied the way the rules say: late fees first, then interest, then principal. Interest is simple daily interest, to the cent. A backdated payment? Pegasus redoes the interest and every payment after it.", "h1:has-text('Payments')");
        await t.Point(page.Locator("label:has-text('Billing group') input"), "A borrower with several loans can pay once. Pegasus splits the payment across the loans and shows the split before anything is posted. Payments are never deleted, only reversed.");

        // Bills and letters
        await Go("billing-statements", "Every month Pegasus makes each borrower's bill, a PDF filled from a template your staff designed. A borrower with several loans gets one bill, and a borrower on automatic debit gets one too.", "label:has-text('Borrower account') input");
        await Go("repayment-disclosures", "The Truth in Lending disclosure is made automatically for new loans and for every change of terms, with the APR, amount financed, finance charge and total of payments. If mail comes back, letters are held until the address is fixed.", "label:has-text('Borrower account') input");

        // Controls and compliance
        await Go("reports/cash-non-cash", "Every night, the Cash and Non-Cash report proves that each change to every loan's balance is explained by a transaction. Anything unexplained is listed for staff to review. That is the check an auditor asks for.", "section.panel");
        await Go("scra-checks", "Pegasus even builds the Department of Defense request file for the Servicemembers Civil Relief Act, and reads the answers back onto each borrower.", "section.panel");

        // Security and help
        if (await page.Locator("nav.sidebar a[href='users']").CountAsync() > 0)
            await Go("users", "Administrators decide, for every single field, whether a person can't see it, can only view it, or can change it. The server enforces this on every save, so it can't be bypassed.", "h2:has-text('People with access')");
        await Go("help", "And staff are never left guessing: every page has a written guide and a narrated video.", "ul.help-list");

        // What's next
        await t.Say(null);
        await t.Box(null);
        await t.Card("Built so far", "Loading, people, loans, interest, payments, billing groups, bills, disclosures, reports and API access");
        await t.Pause(400);
        await t.Card("What's next", "Late-payment actions, ACH files for the bank, credit bureau reporting, and production hosting in the Cloud");
        await t.Pause(400);
        await t.Card("Pegasus", "One system for the whole life of the loan. Let's keep building.");
        await t.Pause(2500);
    }
}
