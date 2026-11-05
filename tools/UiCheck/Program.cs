using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Sls.Application;
using Sls.Application.Billing;
using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

// Drives the website in headless Chrome against a throwaway LocalDB database (README, "How-to guides").
//   setup   create and migrate the database (SMOKE_DB), load sample data, grant the dev login every field
//   ui      start a billing group, post a group payment, upload the bill template, set up the lender, add a message
//   bill    run the billing job for the sample loans
//   shots   capture one picture per guide into docs/help/images
// The website must be running on http://localhost:5299 against the same database for ui and shots.

var repo = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(repo, "ScholarshipLoanServicing.sln"))) repo = Path.GetDirectoryName(repo) ?? throw new InvalidOperationException("Run this from inside the repository.");
var cs = Environment.GetEnvironmentVariable("SMOKE_DB") ?? @"Server=(localdb)\MSSQLLocalDB;Database=Sls_UiCheck;Integrated Security=True;TrustServerCertificate=True;";
var outDir = Environment.GetEnvironmentVariable("SMOKE_OUT") ?? Path.Combine(Path.GetTempPath(), "sls-uicheck");
Directory.CreateDirectory(outDir);
Environment.SetEnvironmentVariable("SMOKE_IMAGES", Environment.GetEnvironmentVariable("SMOKE_IMAGES") ?? Path.Combine(repo, "docs", "help", "images"));
var sample = Path.Combine(repo, "docs", "samples", "InstallmentBillTemplate.pdf");
var login = $@"{Environment.UserDomainName}\{Environment.UserName}";
const string BaseUrl = "http://localhost:5299/";

ServiceProvider Services()
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Security:SsnHmacKey"] = Convert.ToBase64String(new byte[32]),
        ["Business:TimeZone"] = "America/Chicago",
    }).Build());
    services.AddSlsInfrastructure(cs);
    services.AddSlsApplication();
    return services.BuildServiceProvider();
}

async Task Axe(IPage page, string name, string script)
{
    await page.EvaluateAsync(script);
    var result = await page.EvaluateAsync<System.Text.Json.JsonElement>(
        "async () => { const r = await axe.run(document, { runOnly: ['wcag2a','wcag2aa','wcag21a','wcag21aa'] }); return r.violations.map(v => v.id + ': ' + v.nodes.map(n => n.target.join(' ')).slice(0,3).join(' | ')); }");
    var list = result.EnumerateArray().Select(x => x.GetString()).ToList();
    Console.WriteLine($"axe {name}: {(list.Count == 0 ? "no violations" : string.Join("; ", list))}");
}

switch (args[0])
{
    case "setup":
    {
        await using var sp = Services();
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
            await db.Database.MigrateAsync();
            await DevDataSeeder.SeedAsync(db, login);
            var user = await db.AppUsers.SingleAsync(u => u.AdLogin == login);
            var have = await db.UserFieldPermissions.Where(p => p.UserId == user.UserId).Select(p => p.EntityName + "." + p.FieldName).ToListAsync();
            foreach (var f in FieldCatalog.Entities.SelectMany(e => e.Fields).Where(f => !have.Contains(f.Entity + "." + f.Field)))
                db.UserFieldPermissions.Add(new UserFieldPermission { UserId = user.UserId, EntityName = f.Entity, FieldName = f.Field, Access = f.MaxAccess });
            await db.SaveChangesAsync();
        }
        await using (var scope = sp.CreateAsyncScope())
        {
            var keys = scope.ServiceProvider.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Smoke " + Guid.NewGuid().ToString("N")[..6], "SMOKE"));
            LoanLoadItem Loan(string id, decimal principal, decimal payment) => new()
            {
                SourceLoanId = id, LenderCode = DevDataSeeder.LenderCode, LoanTypeCode = "DEMOFIX", LoanOpenDate = new(2026, 10, 1),
                OriginalPrincipalAmount = principal, PrincipalBalance = principal, InterestStartDate = new(2026, 10, 1),
                PaymentTerm = new() { ExpectedPaymentAmount = payment, NumberOfPayments = 12 },
                Borrower = new()
                {
                    FirstName = "Sam", MiddleInitial = "K", LastName = "Smoketest", DateOfBirth = new(1996, 1, 2), Ssn = "123456780",
                    Addresses = [new() { Line1 = "10 Elm St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                },
            };
            foreach (var loan in new[] { Loan("SMK-A", 1000m, 100m), Loan("SMK-B", 500m, 50m) })
            {
                var result = await scope.ServiceProvider.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest { BatchId = "SMOKE", Loans = [loan] }, client!.ApiClientId);
                foreach (var r in result.Results) Console.WriteLine($"{loan.SourceLoanId}: {r.Status} {r.LoanNumber} {string.Join("; ", r.Errors.Select(e => e.ToString()))}");
            }
        }
        break;
    }
    case "bill":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var due = await db.Loans.Where(l => l.SourceLoanId == "SMK-A").Select(l => l.NextPaymentDueDate).SingleAsync();
        var summary = await scope.ServiceProvider.GetRequiredService<BillingService>().RunAsync(due.AddDays(-21), dryRun: false);
        Console.WriteLine($"billed {summary.BilledDate}: {summary.Made.Count} made; problems: {string.Join(" | ", summary.Problems)}");
        foreach (var m in summary.Made)
            Console.WriteLine($"  bill {m.BillingStatementId} {m.AccountNumber} group {m.BillingGroupId} loans {string.Join(",", m.LoanNumbers)} due {m.DueDate} total {m.TotalDue} {m.PrintStatus}");
        break;
    }
    case "look": // look <path> <file.png>: a full-page picture of one page, for checking it by eye
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        await page.GotoAsync(BaseUrl + args[1]);
        await page.Locator("h1, article").First.WaitForAsync(new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1500);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, args[2]), FullPage = true });
        Console.WriteLine(Path.Combine(outDir, args[2]));
        break;
    }
    case "shots":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var loan = await db.Loans.Include(l => l.Parties).SingleAsync(l => l.SourceLoanId == "SMK-A");
        await Shots.RunAsync(BaseUrl, Environment.GetEnvironmentVariable("SMOKE_IMAGES")!, loan.Parties.First(p => p.Role == PartyRoles.Borrower).PersonId,
            loan.LoanId, loan.BillingGroupId ?? 0, loan.LoanNumber, args.Length > 1 ? args[1] : null);
        break;
    }
    case "remake":
    {
        await using var sp = Services();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var bill = await db.BillingStatements.AsNoTracking().Where(b => b.PrintStatus != BillPrintStatuses.Replaced).OrderByDescending(b => b.BillingStatementId).FirstAsync();
        var id = await scope.ServiceProvider.GetRequiredService<BillingService>().RemakeAsync(bill.BillingStatementId, bill.RowVersion);
        var pdf = await db.BillingStatements.Where(b => b.BillingStatementId == id).Select(b => b.PdfContent).SingleAsync();
        await File.WriteAllBytesAsync(Path.Combine(outDir, "remade-bill.pdf"), pdf);
        Console.WriteLine($"re-made {bill.BillingStatementId} as {id}");
        break;
    }
    case "ui":
    {
        var loanA = args[1];
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 }, AcceptDownloads = true });
        var errors = new List<string>();
        page.Console += (_, m) => { if (m.Type == "error") errors.Add(m.Text); };
        var axe = await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js");
        async Task Go(string path) { await page.GotoAsync(BaseUrl + path); await page.Locator("h1").WaitForAsync(new() { Timeout = 30000 }); await page.WaitForTimeoutAsync(1500); }
        async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, name + ".png"), FullPage = true });
        async Task Step(string name, Func<Task> action)
        {
            try { await action(); Console.WriteLine($"OK   {name}"); }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {name}: {ex.Message.Split('\n')[0]}");
                await Shot("fail-" + name.Replace(' ', '-'));
                Console.WriteLine("     page says: " + string.Join(" / ", await page.Locator(".notice, .error, [role=alert], .warn").AllInnerTextsAsync()));
                throw;
            }
        }

        var skip = args.Length > 2 && args[2] == "from-lender";
        var groupId = "";
        if (!skip) await Step("start billing group", async () =>
        {
            await Go("billing-groups");
            var number = page.Locator("label:has-text('Loan number') input").Last;
            await number.FillAsync(loanA);
            await number.PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Start group" }).ClickAsync();
            var heading = page.GetByRole(AriaRole.Heading, new() { NameRegex = new Regex(@"^Billing group \d+") });
            await heading.WaitForAsync();
            groupId = Regex.Match(await heading.InnerTextAsync(), @"\d+").Value;
        });
        if (!skip) await Step("add second loan", async () =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).First.ClickAsync();
            await page.GetByText("Loan added to the group.").WaitForAsync();
            await Shot("1-billing-group");
            await Axe(page, "billing groups", axe);
        });
        if (!skip) await Step("preview group payment", async () =>
        {
            await Go($"payments/group/{groupId}");
            var amount = page.Locator("input[type=number][step='0.01']").First;
            await amount.FillAsync("100");
            await amount.PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Show the split" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Post group payment" }).WaitForAsync();
            Console.WriteLine("     preview: " + string.Join(" || ", await page.Locator("table.grid").Nth(1).Locator("tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            await Shot("2-group-payment-preview");
            await Axe(page, "payments (group)", axe);
        });
        if (!skip) await Step("post group payment", async () =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Post group payment" }).ClickAsync();
            await page.GetByText("Group payment of $100.00 posted").WaitForAsync();
            Console.WriteLine("     group payments: " + string.Join(" || ", await page.Locator("table.grid").Last.Locator("tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
            await Shot("3-group-payment-posted");
        });
        if (!skip) await Step("upload bill template", async () =>
        {
            await Go("bill-templates");
            await page.GetByLabel("Template code").FillAsync("STANDARD");
            await page.GetByLabel("Template code").PressAsync("Tab");
            await page.Locator("input[type=file]").SetInputFilesAsync(sample);
            await page.WaitForTimeoutAsync(1500);
            await page.GetByRole(AriaRole.Button, new() { Name = "Upload" }).ClickAsync();
            await page.GetByText("Bill template STANDARD saved.").WaitForAsync();
            await Shot("4-bill-templates");
            await Axe(page, "bill templates", axe);
        });
        await Step("lender billing tab", async () =>
        {
            await Go("lenders");
            await page.Locator("table.grid tbody button.link").First.ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Billing" }).ClickAsync();
            await page.WaitForTimeoutAsync(1500);
            async Task Fill(string label, string value) { var f = page.Locator($"section.wide label:has-text('{label}') input").First; await f.FillAsync(value); await f.PressAsync("Tab"); }
            await Fill("Address line 1", "PO Box 4471");
            await Fill("City", "Austin");
            await Fill("State / province", "TX");
            await Fill("Postal code", "78711");
            await Fill("Website", "https://www.example.org");
            Console.WriteLine("     template options: " + string.Join(", ", await page.Locator("section.wide label:has-text('Bill template') select option").AllInnerTextsAsync()));
            await page.Locator("section.wide label:has-text('Bill template') select").SelectOptionAsync("STANDARD");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await page.GetByText("Lender saved.").WaitForAsync();
            await Shot("5-lender-billing");
            await Axe(page, "lender billing tab", axe);
        });
        await Step("add bill message", async () =>
        {
            await Go("bill-messages");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a message" }).ClickAsync();
            await page.Locator("section.wide select").First.SelectOptionAsync(new SelectOptionValue { Index = 1 });
            await page.Locator("section.wide select").First.PressAsync("Tab");
            await page.GetByLabel("Title").FillAsync("Thank you");
            await page.GetByLabel("Title").PressAsync("Tab");
            await page.Locator("textarea").FillAsync("Thank you for your payments. Call us if your address changes.");
            await page.Locator("textarea").PressAsync("Tab");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add message" }).ClickAsync();
            await page.GetByText("Message added.").WaitForAsync();
            await Shot("6-bill-messages");
            await Axe(page, "bill messages", axe);
        });
        Console.WriteLine("group " + groupId + "; console errors: " + (errors.Count == 0 ? "none" : string.Join(" | ", errors)));
        break;
    }
    case "ui2":
    {
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 }, AcceptDownloads = true });
        await page.GotoAsync(BaseUrl + $"billing-statements?loan={args[1]}");
        await page.Locator("table.grid tbody tr").First.WaitForAsync(new() { Timeout = 30000 });
        Console.WriteLine("bills: " + string.Join(" || ", await page.Locator("table.grid tbody tr").AllInnerTextsAsync()).Replace('\t', ' '));
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "PDF" }).First.ClickAsync());
        await download.SaveAsAsync(Path.Combine(outDir, "downloaded-bill.pdf"));
        Console.WriteLine("downloaded " + download.SuggestedFilename);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, "7-billing-statements.png"), FullPage = true });
        var axe = await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js");
        await Axe(page, "billing statements", axe);
        await page.GetByRole(AriaRole.Button, new() { Name = "Mark printed" }).First.ClickAsync();
        await page.GetByText("marked printed").WaitForAsync();
        Console.WriteLine("marked printed ok");
        break;
    }
}
