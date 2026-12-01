using Microsoft.Playwright;

/// <summary>Captures one picture per how-to guide into docs/help/images, with a record open where the page has one.</summary>
static class Shots
{
    public static async Task RunAsync(string baseUrl, string imageDir, int personId, int loanId, int groupId, string loanNumber, string? only)
    {
        Directory.CreateDirectory(imageDir);
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 }, DeviceScaleFactor = 1 });

        async Task Open(string path)
        {
            await page.GotoAsync(baseUrl + path);
            await page.Locator("h1").First.WaitForAsync(new() { Timeout = 30000 });
            await page.WaitForTimeoutAsync(1500);
        }
        async Task ClickFirstRow()
        {
            var link = page.Locator("table.grid tbody button.link, table.grid tbody a").First;
            if (await link.CountAsync() > 0) { await link.ClickAsync(); await page.WaitForTimeoutAsync(1500); }
        }

        async Task ShowReport()
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Show report" }).ClickAsync();
            await page.WaitForTimeoutAsync(1500);
        }

        async Task Activity(string kind)
        {
            await Open("reports/activity/" + kind);
            await page.Locator("input[type=date]").FillAsync(DateTime.Today.ToString("yyyy-MM-dd"));
            await page.Keyboard.PressAsync("Tab");
            await ShowReport();
        }

        var shots = new (string Slug, Func<Task> Show)[]
        {
            ("getting-started", () => Open("")),
            ("people", () => Open($"people/{personId}")),
            ("loans", () => Open($"loans/{loanId}")),
            ("payment-terms", async () =>
            {
                // A reduced payment plan worked out but not saved (R-97): one step of 6 payments at $40, then the rest.
                await Open($"payment-terms/{loanId}");
                await page.GetByRole(AriaRole.Button, new() { Name = "Plan reduced payments" }).ClickAsync();
                await page.WaitForTimeoutAsync(800);
                await page.GetByLabel("Step 1 payment").FillAsync("40");
                await page.Keyboard.PressAsync("Tab");
                await page.GetByLabel("Step 1 number of payments").FillAsync("6");
                await page.Keyboard.PressAsync("Tab");
                await page.GetByRole(AriaRole.Button, new() { Name = "Check plan" }).ClickAsync();
                await page.WaitForTimeoutAsync(1500);
            }),
            ("payments", () => Open($"payments/{loanId}")),
            ("billing-groups", () => Open($"billing-groups/{groupId}")),
            ("billing-statements", () => Open($"billing-statements?loan={loanNumber}")),
            ("loan-entry", () => Open("loan-entry")),
            ("lenders", async () => { await Open("lenders"); await ClickFirstRow(); }),
            ("loan-programs", async () => { await Open("loan-programs"); await ClickFirstRow(); }),
            ("variable-rates", async () => { await Open("variable-rates"); await ClickFirstRow(); }),
            ("payment-codes", async () => { await Open("payment-codes"); await ClickFirstRow(); }),
            // The ACH pages show what the "ach" and "achretry" steps added (sample files, a returned debit, notices of change, two retry rows).
            ("ach-files", () => Open("ach-files")),
            ("ach-exceptions", () => Open("ach-exceptions")),
            ("ach-return-rules", () => Open("ach-return-rules")),
            ("job-schedule", () => Open("job-schedule")),
            // The "jobruns" step adds sample runs (a warning and an error not reviewed, a late job); the picture opens the first run listed.
            ("job-runs", async () =>
            {
                await Open("job-runs");
                await page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex(@"^Show run ") }).First.ClickAsync();
                await page.WaitForTimeoutAsync(1500);
            }),
            // The "forgiveness" step adds a submitted batch and a saved one; the picture shows the saved one's preview with its submit controls.
            ("forgiveness-batches", async () =>
            {
                await Open("forgiveness-batches");
                await page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex(@"^Show batch ") }).First.ClickAsync();
                await page.WaitForTimeoutAsync(1500);
            }),
            ("forgiveness-query", async () =>
            {
                await Open("forgiveness-query");
                await page.GetByLabel("Loan type").SelectOptionAsync(new SelectOptionValue { Index = 1 });
                await page.GetByRole(AriaRole.Button, new() { Name = "Show loans" }).ClickAsync();
                await page.WaitForTimeoutAsync(1500);
            }),
            ("bill-messages", async () => { await Open("bill-messages"); await ClickFirstRow(); }),
            ("bill-templates", () => Open("bill-templates")),
            ("repayment-disclosures", () => Open($"repayment-disclosures?loan={loanNumber}")),
            ("scra-checks", async () => { await Open("scra-checks"); await page.GetByRole(AriaRole.Button, new() { Name = "Results" }).First.ClickAsync(); await page.WaitForTimeoutAsync(1500); }),
            ("cash-non-cash", async () => { await Open("reports/cash-non-cash"); await ShowReport(); }),
            ("bills-made", async () => { await Open("reports/bills-made"); await ShowReport(); }),
            ("disclosures-made", async () => { await Open("reports/disclosures-made"); await ShowReport(); }),
            ("delinquent-loans", () => Open("reports/delinquent-loans")),
            ("user-activity", async () =>
            {
                await Open("reports/activity/demographic");
                await page.Locator("input[type=date]").FillAsync(DateTime.Today.ToString("yyyy-MM-dd")); // the sample changes were made today
                await page.Keyboard.PressAsync("Tab");
                await ShowReport();
            }),
            // Not guide pictures: only taken when asked for by name (shots check-financial), to look at the other activity reports.
            ("check-financial", () => Activity("financial")),
            ("check-other", () => Activity("other")),
            ("check-control", () => Activity("control")),
            ("check-security", () => Activity("security")),
            ("users", async () => { await Open("users"); await ClickFirstRow(); }),
            ("permission-templates", async () => { await Open("permission-templates"); await ClickFirstRow(); }),
            ("settings", () => Open("settings")),
            ("api-clients", () => Open("api-clients")),
            ("call-queue", () => Open("call-queue")),
            ("delinquency-actions", async () =>
            {
                await Open("delinquency-actions");
                await page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
                await page.WaitForTimeoutAsync(1500);
            }),
            ("email-templates", async () =>
            {
                // Sample wording typed in, never saved.
                await Open("email-templates");
                async Task Fill(string label, string value) { await page.Locator($"label:has-text('{label}') input, label:has-text('{label}') textarea").First.FillAsync(value); await page.Keyboard.PressAsync("Tab"); }
                await Fill("Template code", "LATE10");
                await Fill("Description", "First late reminder");
                await Fill("Subject", "Your loan {LoanNumber} payment is past due");
                await Fill("Text", "Dear {FirstName},\n\nYour payment of {ScheduledPayment} for loan {LoanNumber} (account {AccountNumber}-{RoleCode}) was due on {NextPaymentDueDate}. "
                    + "{AmountPastDue} is now past due. Please call {BorrowerCallCenterPhone} if you need help.");
            }),
            ("email-server", async () =>
            {
                // Sample values typed in, never saved.
                await Open("email-server");
                async Task Fill(string label, string value) { await page.Locator($"label:has-text('{label}') input").First.FillAsync(value); await page.Keyboard.PressAsync("Tab"); }
                await Fill("Server address", "smtp.example.com");
                await Fill("Login", "pegasus-mailer");
                await Fill("From address", "servicing@example.com");
                await Fill("From name", "Scholarship Loan Servicing");
            }),
        };
        foreach (var (slug, show) in shots.Where(s => only is null ? !s.Slug.StartsWith("check-") : s.Slug == only))
        {
            try
            {
                await show();
                await page.EvaluateAsync("() => document.activeElement?.blur()");
                await page.Mouse.MoveAsync(1270, 890);
                await page.WaitForTimeoutAsync(300);
                await page.ScreenshotAsync(new() { Path = Path.Combine(imageDir, slug + ".png") });
                Console.WriteLine($"OK   {slug}");
            }
            catch (Exception ex) { Console.WriteLine($"FAIL {slug}: {ex.Message.Split('\n')[0]}"); }
        }
    }
}
