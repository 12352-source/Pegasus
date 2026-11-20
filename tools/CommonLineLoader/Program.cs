using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommonLineLoader;

// CommonLine 4 Application Send file  ->  Pegasus add-loan JSON  ->  POST /api/v1/loan-loads
// Stand-alone demo tool. See README.md in this folder.

var opt = Options.Parse(args);
if (opt.Help || (opt.Files.Count == 0 && opt.Watch is null))
{
    Console.WriteLine(Options.Usage);
    return opt.Help ? 0 : 2;
}

var routing = Routing.Load(opt.RoutingPath);
var json = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

if (opt.Watch is { } folder)
{
    Directory.CreateDirectory(folder);
    var done = Directory.CreateDirectory(Path.Combine(folder, "processed")).FullName;
    var bad = Directory.CreateDirectory(Path.Combine(folder, "failed")).FullName;
    Console.WriteLine($"Watching {Path.GetFullPath(folder)} for CommonLine files (Ctrl+C to stop)...");
    while (true)
    {
        foreach (var f in Directory.GetFiles(folder))
        {
            if (!WaitUntilReadable(f)) continue;
            var ok = await ProcessAsync(f);
            var target = Path.Combine(ok ? done : bad, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Path.GetFileName(f)}");
            File.Move(f, target);
        }
        await Task.Delay(1500);
    }
}

var allOk = true;
foreach (var f in opt.Files) allOk &= await ProcessAsync(f);
return allOk ? 0 : 1;

static bool WaitUntilReadable(string path)
{
    for (var i = 0; i < 10; i++)
    {
        try { using var s = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None); return true; }
        catch (IOException) { Thread.Sleep(300); }
    }
    return false;
}

async Task<bool> ProcessAsync(string path)
{
    Banner($"File: {Path.GetFileName(path)}");
    Cl4File file;
    try { file = Cl4File.Read(path); }
    catch (Exception e) { Fail($"Can't read the file: {e.Message}"); return false; }

    if (file.Applications.Count == 0) { Fail("No @1 application records found. Is this a CommonLine Application Send file?"); return false; }
    Console.WriteLine($"  {file.Applications.Count} application(s) read.");

    var loans = new JsonArray();
    var skipped = 0;
    foreach (var app in file.Applications)
    {
        var c = Cl4Converter.Convert(app, routing, opt.ShiftDays);
        if (c.Loan is null)
        {
            skipped++;
            Fail($"{c.Label}: not sent: {string.Join("; ", c.Problems)}");
            continue;
        }
        Console.WriteLine($"  ✔ {c.Label}");
        foreach (var n in c.Notes) Console.WriteLine($"      · {n}");
        loans.Add(c.Loan);
    }
    if (loans.Count == 0) return false;

    var batchId = Cl4Converter.BatchId(file);
    var request = new JsonObject { ["batchId"] = batchId, ["loans"] = loans };

    if (opt.DryRun || opt.ShowJson)
    {
        Console.WriteLine();
        Console.WriteLine(opt.DryRun ? "  JSON that would be sent (SSN and license masked):" : "  JSON sent (SSN and license masked):");
        var shown = (JsonObject)request.DeepClone();
        Mask(shown);
        Console.WriteLine(shown.ToJsonString(json));
    }
    if (opt.DryRun) { Console.WriteLine("  Dry run: nothing was sent."); return skipped == 0; }

    if (string.IsNullOrWhiteSpace(opt.ApiKey)) { Fail("No API key. Use --api-key or set PEGASUS_API_KEY."); return false; }

    using var http = new HttpClient { BaseAddress = new Uri(opt.Url), Timeout = TimeSpan.FromSeconds(60) };
    http.DefaultRequestHeaders.Add("X-Api-Key", opt.ApiKey);
    HttpResponseMessage response;
    try
    {
        using var body = new StringContent(request.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        Console.WriteLine($"\n  Sending {loans.Count} loan(s) to {opt.Url} as batch {batchId} ...");
        response = await http.PostAsync("api/v1/loan-loads", body);
    }
    catch (Exception e) { Fail($"Couldn't reach Pegasus: {e.Message}"); return false; }

    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode)
    {
        Fail($"Pegasus answered {(int)response.StatusCode} {response.ReasonPhrase}. {Truncate(text, 600)}");
        return false;
    }

    var reply = JsonNode.Parse(text)!;
    var loaded = true;
    foreach (var r in reply["results"]!.AsArray())
    {
        var status = (string?)r!["status"];
        switch (status)
        {
            case "LOADED":
                Ok($"{r["sourceLoanId"]}: LOADED  loan {r["loanNumber"]}, borrower account {r["borrowerAccountNumber"]}");
                if (r["paymentTerm"] is JsonObject t)
                    Console.WriteLine($"      payment {t["expectedPaymentAmount"]} x {t["numberOfPayments"]}, first due {t["firstPaymentDueDate"]}");
                break;
            case "DUPLICATE":
                Warn($"{r["sourceLoanId"]}: DUPLICATE (already loaded as loan {r["loanNumber"]}); nothing changed");
                break;
            default:
                loaded = false;
                Fail($"{r["sourceLoanId"]}: REJECTED  (sent lender '{loans.FirstOrDefault(l => (string?)l!["sourceLoanId"] == (string?)r["sourceLoanId"])?["lenderCode"]}', loan type '{loans.FirstOrDefault(l => (string?)l!["sourceLoanId"] == (string?)r["sourceLoanId"])?["loanTypeCode"]}')");
                foreach (var e in r["errors"]!.AsArray()) Console.WriteLine($"      - {e!["field"]}: {e["message"]}");
                break;
        }
        foreach (var w in r["warnings"]?.AsArray() ?? [])
            Console.WriteLine($"      note: {w!["message"]}");
    }
    Console.WriteLine($"\n  Received {reply["received"]}, loaded {reply["loaded"]}, duplicates {reply["duplicates"]}, rejected {reply["rejected"]}.");
    return loaded && skipped == 0;
}

static void Mask(JsonNode? node)
{
    switch (node)
    {
        case JsonObject o:
            foreach (var key in o.Select(p => p.Key).ToList())
            {
                if (key == "ssn" && o[key] is JsonValue s) o[key] = "*****" + ((string?)s ?? "")[^Math.Min(4, ((string?)s ?? "").Length)..];
                else if (key == "driverLicense" && o[key] is JsonObject d && d["number"] is not null) d["number"] = "******";
                else Mask(o[key]);
            }
            break;
        case JsonArray a:
            foreach (var x in a) Mask(x);
            break;
    }
}

static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "...";
static void Banner(string s) { Console.ForegroundColor = ConsoleColor.Cyan; Console.WriteLine($"\n== {s}"); Console.ResetColor(); }
static void Ok(string s) { Console.ForegroundColor = ConsoleColor.Green; Console.WriteLine($"  ✔ {s}"); Console.ResetColor(); }
static void Warn(string s) { Console.ForegroundColor = ConsoleColor.Yellow; Console.WriteLine($"  ! {s}"); Console.ResetColor(); }
static void Fail(string s) { Console.ForegroundColor = ConsoleColor.Red; Console.WriteLine($"  ✘ {s}"); Console.ResetColor(); }

internal sealed class Options
{
    public List<string> Files { get; } = [];
    public string? Watch { get; private set; }
    public string Url { get; private set; } = Environment.GetEnvironmentVariable("PEGASUS_URL") ?? "http://localhost:5180";
    public string? ApiKey { get; private set; } = Environment.GetEnvironmentVariable("PEGASUS_API_KEY");
    public string RoutingPath { get; private set; } = Path.Combine(AppContext.BaseDirectory, "routing.json");
    public bool DryRun { get; private set; }
    public bool ShowJson { get; private set; }
    public bool Help { get; private set; }
    public int ShiftDays { get; private set; }

    public const string Usage = """
        CommonLineLoader: sends CommonLine 4 Application Send files to Pegasus.

          CommonLineLoader <file> [<file> ...]      convert and send
          CommonLineLoader --watch <folder>         send every file dropped in the folder
                                                    (sent files move to processed\, bad ones to failed\)

          --dry-run              show the JSON, send nothing (no API key needed)
          --show-json            also show the JSON when sending
          --url <address>        Pegasus API address  (or PEGASUS_URL; default http://localhost:5180)
          --api-key <key>        API key              (or PEGASUS_API_KEY)
          --routing <file>       lender/loan type table used when a loan has no @2 PG record (default routing.json)
          --shift-to-today       move the loan dates so the newest date is today (old sample files look badly past due)
        """;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        DateOnly? shiftTarget = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h" or "/?": o.Help = true; break;
                case "--dry-run": o.DryRun = true; break;
                case "--show-json": o.ShowJson = true; break;
                case "--watch": o.Watch = args[++i]; break;
                case "--url": o.Url = args[++i]; break;
                case "--api-key": o.ApiKey = args[++i]; break;
                case "--routing": o.RoutingPath = args[++i]; break;
                case "--shift-to-today": shiftTarget = DateOnly.FromDateTime(DateTime.Today); break;
                default: o.Files.Add(args[i]); break;
            }
        }
        if (!o.Url.EndsWith('/')) o.Url += "/";
        if (shiftTarget is { } today) o.ShiftDays = ShiftFor(o.Files, today);
        return o;
    }

    // One shift for the whole run: newest signature date in the given files -> today.
    static int ShiftFor(List<string> files, DateOnly today)
    {
        var newest = DateOnly.MinValue;
        foreach (var f in files.Where(File.Exists))
            foreach (var line in File.ReadLines(f).Where(l => l.StartsWith("@1") && l.Length >= 205))
                if (DateOnly.TryParseExact(line.Substring(197, 8), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) && d > newest) newest = d;
        return newest == DateOnly.MinValue ? 0 : today.DayNumber - newest.DayNumber;
    }
}
