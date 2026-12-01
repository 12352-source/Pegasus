using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Sls.Application.LoanLoad;
using Sls.Domain;
using Sls.Infrastructure;

/// <summary>
/// The accessibility check (docs/01-requirements.md, "Accessibility"; docs/05-website-pages.md): scans every page and tab of the website with axe-core
/// against WCAG 2.1 A and AA, and exits with 1 if anything fails. The pages are found from the <c>@page</c> lines in src/Sls.Web, so a new page is
/// covered without anyone adding it to a list. For each page it also scans every tab, and the state after each "Add a ..." button that opens a new row.
/// Run it before every release (README, "Accessibility check").
/// </summary>
static class Accessibility
{
    private static readonly string[] Tags = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"];
    private static readonly string[] ActivityKinds = ["financial", "demographic", "other", "control", "security"];

    /// <summary>A deferred loan with its deferment, so the Deferment tab, the Deferred Loans report and the Payment Terms notice have something to show.</summary>
    public static async Task PrepareAsync(ServiceProvider sp)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        if (await db.Loans.AnyAsync(l => l.SourceLoanId == "SMK-DEFERRED")) return;
        var template = await db.Loans.AsNoTracking().Where(l => l.SourceLoanId == "SMK-A").Select(l => new { l.LoanTypeCode, l.Lender.LenderCode }).SingleAsync();
        foreach (var code in new[] { "INSCHOOL", "FORBEAR" })
            if (await db.DefermentTypes.AnyAsync(t => t.DefermentTypeCode == code) && !await db.LoanProgramDefermentTypes.AnyAsync(a => a.LoanTypeCode == template.LoanTypeCode && a.DefermentTypeCode == code))
                db.LoanProgramDefermentTypes.Add(new LoanProgramDefermentType { LoanTypeCode = template.LoanTypeCode, DefermentTypeCode = code });
        await db.SaveChangesAsync();

        var keys = scope.ServiceProvider.GetRequiredService<ApiClientService>();
        var client = await keys.AuthenticateAsync(await keys.CreateAsync("A11y " + Guid.NewGuid().ToString("N")[..6], "SMOKE"));
        var result = await scope.ServiceProvider.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
        {
            BatchId = "A11Y",
            Loans =
            [
                new()
                {
                    SourceLoanId = "SMK-DEFERRED", LenderCode = template.LenderCode, LoanTypeCode = template.LoanTypeCode, LoanOpenDate = new(2026, 10, 1),
                    OriginalPrincipalAmount = 800m, PrincipalBalance = 800m, InterestStartDate = new(2026, 10, 1), PaymentTerm = new() { ExpectedPaymentAmount = 80m, NumberOfPayments = 12 },
                    Borrower = new()
                    {
                        FirstName = "Dee", LastName = "Deferred", DateOfBirth = new(1997, 3, 4), Ssn = "123456781",
                        Addresses = [new() { Line1 = "12 Oak St", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                    },
                },
            ],
        }, client!.ApiClientId);
        if (result.Results[0].Status != LoanLoadStatuses.Loaded) throw new InvalidOperationException("The sample deferred loan wasn't loaded: " + string.Join("; ", result.Results[0].Errors));

        // Make it deferred the way the Deferment tab does: no due date, no current term, an open deferment.
        var loan = await db.Loans.Include(l => l.PaymentTerms).SingleAsync(l => l.SourceLoanId == "SMK-DEFERRED");
        var prior = (loan.NextPaymentDueDate, loan.CurrentPaymentTermId);
        loan.LoanStatus = LoanStatuses.Deferred;
        loan.LoanStatusDate = DateOnly.FromDateTime(DateTime.Today);
        loan.NextPaymentDueDate = null;
        loan.PaymentDueDay = null;
        loan.CurrentPaymentTermId = null;
        loan.RepaymentTriggerDate = DateOnly.FromDateTime(DateTime.Today).AddDays(61);
        db.LoanDeferments.Add(new LoanDeferment
        {
            LoanId = loan.LoanId, DefermentTypeCode = "INSCHOOL", StartDate = DateOnly.FromDateTime(DateTime.Today), ExpectedEndDate = DateOnly.FromDateTime(DateTime.Today).AddDays(60),
            Status = DefermentStatuses.Open, Note = "Sample deferment for the accessibility check.", PriorNextPaymentDueDate = prior.NextPaymentDueDate, PriorCurrentPaymentTermId = prior.CurrentPaymentTermId,
        });
        await db.SaveChangesAsync();
        Console.WriteLine("sample deferred loan SMK-DEFERRED added");
    }

    private sealed record Finding(string Where, string Rule, string Impact, string Help, string HelpUrl, List<string> Targets);

    public static async Task<int> RunAsync(string repo, string baseUrl, string outDir, ServiceProvider sp, string? onlyPage)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlsDbContext>();
        var ids = new Dictionary<string, string?>
        {
            ["LoanId"] = (await db.Loans.AsNoTracking().OrderBy(l => l.LoanId).Select(l => (int?)l.LoanId).FirstOrDefaultAsync())?.ToString(),
            ["PersonId"] = (await db.People.AsNoTracking().OrderBy(p => p.PersonId).Select(p => (int?)p.PersonId).FirstOrDefaultAsync())?.ToString(),
            ["GroupId"] = (await db.BillingGroups.AsNoTracking().OrderBy(g => g.BillingGroupId).Select(g => (int?)g.BillingGroupId).FirstOrDefaultAsync())?.ToString(),
            ["Slug"] = "loans",
        };

        var routes = Directory.EnumerateFiles(Path.Combine(repo, "src", "Sls.Web", "Components"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f)).Select(l => Regex.Match(l, "^@page \"(?<r>[^\"]+)\"")).Where(m => m.Success).Select(m => m.Groups["r"].Value)
            .Distinct().OrderBy(r => r, StringComparer.Ordinal).ToList();

        var targets = new List<(string Label, string Path)>();
        var skipped = new List<string>();
        foreach (var route in routes)
        {
            if (onlyPage is not null && !route.Contains(onlyPage, StringComparison.OrdinalIgnoreCase)) continue;
            var matches = Regex.Matches(route, @"\{(?<n>\w+)(:\w+)?\}");
            if (matches.Count == 0) { targets.Add((route, route)); continue; }
            if (matches.Count == 1 && matches[0].Groups["n"].Value == "KindSlug")
            {
                foreach (var kind in ActivityKinds) targets.Add(($"{route} ({kind})", Regex.Replace(route, @"\{KindSlug\}", kind)));
                continue;
            }
            var path = route;
            var missing = false;
            foreach (Match m in matches)
            {
                if (ids.GetValueOrDefault(m.Groups["n"].Value) is { } value) path = path.Replace(m.Value, value);
                else missing = true;
            }
            if (missing) skipped.Add(route + " (no sample record to open it with)");
            else targets.Add((route, path));
        }

        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 1000 } });
        var consoleErrors = new List<string>();
        page.Console += (_, m) => { if (m.Type == "error") consoleErrors.Add(m.Text); };
        page.Response += (_, r) => { if (r.Status >= 400) consoleErrors.Add($"{r.Status} {r.Url}"); };
        var axeCache = Path.Combine(outDir, "axe-4.10.2.min.js");
        if (!File.Exists(axeCache)) await File.WriteAllTextAsync(axeCache, await new HttpClient().GetStringAsync("https://cdnjs.cloudflare.com/ajax/libs/axe-core/4.10.2/axe.min.js"));
        var axe = await File.ReadAllTextAsync(axeCache);

        // The check must be able to fail: axe has to flag an image with no text alternative and a button with no name, or the scan means nothing.
        await page.SetContentAsync("<!doctype html><html lang=\"en\"><head><title>t</title></head><body><main><h1>t</h1><img src=\"data:,\"><button></button></main></body></html>");
        await page.EvaluateAsync(axe);
        var probe = await page.EvaluateAsync<JsonElement>("async (tags) => (await axe.run(document, { runOnly: tags })).violations.map(v => v.id)", Tags);
        var probeIds = probe.EnumerateArray().Select(x => x.GetString()).ToList();
        if (!probeIds.Contains("image-alt") || !probeIds.Contains("button-name"))
        {
            Console.WriteLine("The accessibility check's self-test failed: axe did not flag a known-bad page, so no result can be trusted. It found: " + string.Join(", ", probeIds));
            return 2;
        }
        Console.WriteLine("self-test: axe flags a known-bad page (" + string.Join(", ", probeIds) + ")");

        var findings = new List<Finding>();
        var scans = 0;
        var notReviewed = 0;
        var undecided = new List<string>();

        async Task Scan(string where)
        {
            scans++;
            await page.EvaluateAsync(axe);
            var json = await page.EvaluateAsync<JsonElement>(
                "async (tags) => { const r = await axe.run(document, { runOnly: tags }); return { v: r.violations.map(v => ({ id: v.id, impact: v.impact, help: v.help, url: v.helpUrl, nodes: v.nodes.map(n => n.target.join(' ')).slice(0, 5) })), incomplete: r.incomplete.map(i => i.id + ' (' + i.nodes.length + '): ' + i.nodes.map(n => n.target.join(' ')).slice(0, 2).join(' | ')) }; }", Tags);
            foreach (var i in json.GetProperty("incomplete").EnumerateArray()) { notReviewed++; undecided.Add($"{where}: {i.GetString()}"); }
            foreach (var v in json.GetProperty("v").EnumerateArray())
                findings.Add(new Finding(where, v.GetProperty("id").GetString()!, v.GetProperty("impact").GetString() ?? "", v.GetProperty("help").GetString()!,
                    v.GetProperty("url").GetString()!, v.GetProperty("nodes").EnumerateArray().Select(n => n.GetString()!).ToList()));
        }

        async Task Open(string path)
        {
            await page.GotoAsync(baseUrl + path.TrimStart('/'));
            await page.Locator("h1").First.WaitForAsync(new() { Timeout = 30000 });
            await page.WaitForTimeoutAsync(1500);
        }

        foreach (var (label, path) in targets)
        {
            var before = findings.Count;
            try
            {
                await Open(path);
                await Scan(label);

                // Every tab.
                var tabs = await page.GetByRole(AriaRole.Tab).AllInnerTextsAsync();
                foreach (var tab in tabs.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct())
                {
                    await page.GetByRole(AriaRole.Tab, new() { Name = tab, Exact = true }).First.ClickAsync();
                    await page.WaitForTimeoutAsync(1500);
                    await Scan($"{label} › {tab} tab");
                }

                // The state after each button that opens a new row or form ("Add a ...").
                var addButtons = await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Add an? ", RegexOptions.IgnoreCase) }).AllInnerTextsAsync();
                foreach (var name in addButtons.Select(t => t.Trim()).Distinct())
                {
                    await Open(path);
                    var button = page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).First;
                    if (!await button.IsVisibleAsync() || !await button.IsEnabledAsync()) continue;
                    await button.ClickAsync();
                    await page.WaitForTimeoutAsync(1000);
                    await Scan($"{label} › after \"{name}\"");
                }

                // The detail panel under a list ("Show file ...").
                var showButtons = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show file ") });
                if (await showButtons.CountAsync() > 0)
                {
                    await Open(path);
                    await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show file ") }).First.ClickAsync();
                    await page.WaitForTimeoutAsync(1200);
                    await Scan($"{label} › a file's details");
                }
                // The results of a query page ("Show loans"), and the message when its filter makes no sense.
                var showLoans = page.GetByRole(AriaRole.Button, new() { Name = "Show loans", Exact = true });
                if (await showLoans.CountAsync() > 0)
                {
                    await Open(path);
                    await showLoans.First.ClickAsync();
                    await page.WaitForTimeoutAsync(1500);
                    await Scan($"{label} › the loans shown");
                    // With one loan type chosen, the page also offers to save the list as a batch.
                    var loanType = page.GetByLabel("Loan type");
                    if (await loanType.CountAsync() > 0 && await loanType.Locator("option").CountAsync() > 1)
                    {
                        await loanType.SelectOptionAsync(new SelectOptionValue { Index = 1 });
                        await showLoans.First.ClickAsync();
                        await page.WaitForTimeoutAsync(1500);
                        await Scan($"{label} › the loans shown for one loan type");
                    }
                    await page.GetByLabel("Interest rate from (%)").FillAsync("5");
                    await page.GetByLabel("Interest rate to (%)").FillAsync("1");
                    await page.GetByLabel("Interest rate to (%)").PressAsync("Tab");
                    await showLoans.First.ClickAsync();
                    await page.WaitForTimeoutAsync(1000);
                    await Scan($"{label} › a filter that makes no sense");
                }
                // A batch's details and its preview ("Show batch ..."), for a submitted one and a saved one (which also has the submit controls).
                var showBatches = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show batch ") });
                for (var i = 0; i < Math.Min(2, await showBatches.CountAsync()); i++)
                {
                    await Open(path);
                    await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show batch ") }).Nth(i).ClickAsync();
                    await page.WaitForTimeoutAsync(1200);
                    await Scan($"{label} › a batch's details ({i + 1})");
                    var reverseAll = page.GetByRole(AriaRole.Button, new() { Name = "Reverse the whole batch", Exact = true });
                    if (await reverseAll.CountAsync() > 0)
                    {
                        await reverseAll.ClickAsync();
                        await page.WaitForTimeoutAsync(800);
                        await Scan($"{label} › asked to confirm reversing the batch ({i + 1})");
                    }
                }
                // A job run's details ("Show run ..."): its output, and the review box for one that is not reviewed.
                var showRuns = page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show run ") });
                for (var i = 0; i < Math.Min(2, await showRuns.CountAsync()); i++)
                {
                    await Open(path);
                    await page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex(@"^Show run ") }).Nth(i).ClickAsync();
                    await page.WaitForTimeoutAsync(1200);
                    await Scan($"{label} › a run's details ({i + 1})");
                }
                Console.WriteLine($"{(findings.Count == before ? "OK  " : "FAIL")} {label}{(tabs.Count > 0 ? $" ({tabs.Count} tabs)" : "")}");
            }
            catch (Exception ex)
            {
                findings.Add(new Finding(label, "page-did-not-load", "serious", ex.Message.Split('\n')[0], "", []));
                Console.WriteLine($"FAIL {label}: the page didn't load: {ex.Message.Split('\n')[0]}");
            }
        }

        var report = new StringBuilder();
        report.AppendLine($"# Accessibility check, {DateTime.Now:yyyy-MM-dd HH:mm}");
        report.AppendLine($"axe-core 4.10.2, {string.Join(", ", Tags)}. {targets.Count} pages, {scans} scans, {findings.Count} violations, {notReviewed} items axe could not decide (check by hand).");
        foreach (var s in skipped) report.AppendLine($"- skipped: {s}");
        foreach (var group in findings.GroupBy(f => (f.Rule, f.Impact, f.Help, f.HelpUrl)).OrderBy(g => g.Key.Impact switch { "critical" => 0, "serious" => 1, "moderate" => 2, _ => 3 }))
        {
            report.AppendLine().AppendLine($"## {group.Key.Rule} ({group.Key.Impact}): {group.Key.Help}").AppendLine(group.Key.HelpUrl);
            foreach (var f in group) report.AppendLine($"- {f.Where}: {string.Join(" | ", f.Targets)}");
        }
        if (undecided.Count > 0) { report.AppendLine().AppendLine("## Items axe could not decide (check by hand)"); foreach (var u in undecided) report.AppendLine("- " + u); }
        var path2 = Path.Combine(outDir, "accessibility.md");
        await File.WriteAllTextAsync(path2, report.ToString());

        Console.WriteLine();
        Console.WriteLine($"{targets.Count} pages, {scans} scans (pages, tabs and added rows): {(findings.Count == 0 ? "NO VIOLATIONS" : findings.Count + " VIOLATIONS")}; {notReviewed} items to check by hand; {skipped.Count} skipped.");
        foreach (var s in skipped) Console.WriteLine("  skipped: " + s);
        foreach (var group in findings.GroupBy(f => f.Rule))
            Console.WriteLine($"  {group.Key}: {group.Count()} places, e.g. {group.First().Where}: {string.Join(" | ", group.First().Targets.Take(2))}");
        Console.WriteLine($"Full report: {path2}");
        if (consoleErrors.Count > 0) Console.WriteLine("Browser console errors: " + string.Join(" | ", consoleErrors.Distinct().Take(5)));
        return findings.Count == 0 ? 0 : 1;
    }
}
