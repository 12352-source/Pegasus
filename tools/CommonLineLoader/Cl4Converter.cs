using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CommonLineLoader;

/// <summary>One @1 application and the records that follow it (@2, @4, @5, @7) up to the next @1.</summary>
public sealed class Cl4Application
{
    public string Main { get; init; } = "";
    public List<string> Others { get; } = [];
    public IEnumerable<string> Of(string code) => Others.Where(r => r.StartsWith(code, StringComparison.Ordinal));
}

public sealed class Cl4File
{
    public string? Header { get; init; }
    public string? Trailer { get; init; }
    public List<Cl4Application> Applications { get; } = [];

    /// <summary>Records are 880 wide plus CR LF (Application Send File layout, release 4).</summary>
    public static Cl4File Read(string path)
    {
        var file = new Cl4File { Header = null };
        string? header = null, trailer = null;
        var apps = new List<Cl4Application>();
        Cl4Application? current = null;
        foreach (var raw in File.ReadAllLines(path))
        {
            if (raw.Length < 2) continue;
            var code = raw[..2];
            switch (code)
            {
                case "@H": header = raw; break;
                case "@T": trailer = raw; break;
                case "@1": current = new Cl4Application { Main = raw }; apps.Add(current); break;
                default: current?.Others.Add(raw); break;
            }
        }
        var result = new Cl4File { Header = header, Trailer = trailer };
        result.Applications.AddRange(apps);
        return result;
    }
}

/// <summary>The lender and loan type Pegasus needs, which CommonLine does not carry.</summary>
public sealed record Route(string LenderCode, string LoanTypeCode, string How);

public sealed class Routing
{
    public List<RouteRule> Routes { get; set; } = [];
    public string? DefaultLenderCode { get; set; }
    public string? DefaultLoanTypeCode { get; set; }

    public sealed class RouteRule
    {
        public string? LenderId { get; set; }
        public string? AlternativeProgramTypeCode { get; set; }
        public string? LenderCode { get; set; }
        public string? LoanTypeCode { get; set; }
    }

    public static Routing Load(string path) =>
        File.Exists(path)
            ? JsonSerializer.Deserialize<Routing>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new()
            : new();
}

public sealed record Conversion(JsonObject? Loan, string Label, List<string> Problems, List<string> Notes);

/// <summary>
/// Field positions are from the NCHELP CommonLine Release 4 Application Send File description (07/30/1999) and the
/// @5 and @7 addenda, checked against a real file. Positions are 1-based like the documents.
/// </summary>
public static class Cl4Converter
{
    // The Pegasus routing record we defined for the @2 (unique supplemental) area. See README.md in this folder.
    public const string RoutingVendor = "HNET";
    public const string RoutingLayout = "PG";

    static string F(string rec, int start, int len)
    {
        if (start > rec.Length) return "";
        return rec.Substring(start - 1, Math.Min(len, rec.Length - start + 1)).Trim();
    }

    static readonly TextInfo Title = CultureInfo.GetCultureInfo("en-US").TextInfo;
    static string? Name(string s) => s.Length == 0 ? null : Title.ToTitleCase(s.ToLowerInvariant());

    static string? Date(string s)
    {
        if (s.Length != 8 || !DateOnly.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return null;
        return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    static decimal Dollars(string s) => decimal.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    static string? Phone(string s)
    {
        var digits = new string(s.Where(char.IsDigit).ToArray());
        if (digits.Length == 11 && digits[0] == '1') digits = digits[1..];
        return digits.Length == 10 ? "+1" + digits : null;
    }

    static JsonArray? Phones(string s) => Phone(s) is { } p ? new JsonArray(new JsonObject { ["number"] = p, ["type"] = "H" }) : null;

    static JsonArray? Address(string l1, string l2, string city, string state, string zip, string suffix)
    {
        if (l1.Length == 0 || city.Length == 0 || state.Length != 2 || zip.Length != 5) return null;
        var postal = suffix.Length == 4 && suffix != "0000" && suffix.All(char.IsDigit) ? $"{zip}-{suffix}" : zip;
        return new JsonArray(new JsonObject
        {
            ["type"] = "MAILING", ["countryCode"] = "US", ["line1"] = Name(l1), ["line2"] = Name(l2),
            ["city"] = Name(city), ["stateProvince"] = state.ToUpperInvariant(), ["postalCode"] = postal,
        });
    }

    public static Route? FindRoute(Cl4Application app, Routing routing)
    {
        // 1. Preferred: the @2 record carries the Pegasus codes (so the sender decides, no table to maintain here).
        foreach (var r in app.Of("@2"))
        {
            if (F(r, 3, 4) == RoutingVendor && F(r, 7, 2) == RoutingLayout)
            {
                // Codes never contain spaces: take the first word, so leftovers from an overtyped record are ignored.
                var lender = F(r, 9, 12).Split(' ')[0]; var type = F(r, 21, 12).Split(' ')[0];
                if (lender.Length > 0 && type.Length > 0) return new Route(lender, type, "from the @2 record");
            }
        }
        // 2. Fall back to the routing.json table, keyed by the @1 Lender ID and Alternative Loan Program Type Code.
        var m = app.Main;
        var lenderId = F(m, 488, 6);
        if (lenderId.Length == 0) lenderId = F(m, 172, 6);
        var program = F(m, 670, 3);
        var rule = routing.Routes.FirstOrDefault(x => x.LenderId == lenderId && (x.AlternativeProgramTypeCode is null || x.AlternativeProgramTypeCode == program))
                   ?? routing.Routes.FirstOrDefault(x => x.LenderId == lenderId && x.AlternativeProgramTypeCode is null);
        if (rule?.LenderCode is { } lc && rule.LoanTypeCode is { } tc) return new Route(lc, tc, $"from routing.json (lender id {lenderId}, program {program})");
        if (routing.DefaultLenderCode is { } dl && routing.DefaultLoanTypeCode is { } dt) return new Route(dl, dt, "routing.json default");
        return null;
    }

    public static Conversion Convert(Cl4Application app, Routing routing, int shiftDays = 0)
    {
        var m = app.Main;
        var problems = new List<string>();
        var notes = new List<string>();

        var sourceLoanId = F(m, 206, 17);
        if (sourceLoanId.Length == 0) sourceLoanId = F(m, 840, 36); // fall back to the GUID the sender put at the end
        var last = F(m, 4, 35); var first = F(m, 39, 12);
        var label = $"{sourceLoanId} ({Name(first)} {Name(last)})";

        if (F(m, 3, 1) != "A") notes.Add($"record type '{F(m, 3, 1)}' is not a new application (A)");
        if (sourceLoanId.Length == 0) problems.Add("no CommonLine Unique Identifier");
        if (last.Length == 0 || first.Length == 0) problems.Add("borrower name is missing");
        var ssn = F(m, 52, 9);
        if (ssn.Length != 9 || !ssn.All(char.IsDigit)) problems.Add("borrower SSN is missing or not 9 digits");

        var route = FindRoute(app, routing);
        if (route is null) problems.Add("don't know which Pegasus lender and loan type to use (add an @2 PG record or a routing.json entry)");
        else notes.Add($"lender {route.LenderCode}, loan type {route.LoanTypeCode} {route.How}");

        // Amount: what the lender approved, else what the school certified, else what the borrower asked for.
        var amount = Dollars(F(m, 509, 5));
        var amountFrom = "approved amount";
        if (amount == 0) { amount = Dollars(F(m, 468, 5)); amountFrom = "certified amount"; }
        if (amount == 0) { var req = F(m, 188, 6); if (req != "999999") amount = Dollars(req); amountFrom = "requested amount"; }
        if (amount <= 0) problems.Add("no loan amount (approved, certified or requested)");
        else notes.Add($"amount {amount:N2} is the {amountFrom}");

        // Dates: signed date opens the loan; interest starts at the first disbursement, else the loan period start.
        var open = Date(F(m, 198, 8)) ?? Date(F(m, 355, 8));
        var interestStart = Date(F(m, 412, 8)) ?? Date(F(m, 355, 8)) ?? open;
        if (open is null || interestStart is null) problems.Add("no usable signature, disbursement or loan period date");
        if (shiftDays != 0 && open is not null && interestStart is not null)
        {
            open = DateOnly.ParseExact(open, "yyyy-MM-dd").AddDays(shiftDays).ToString("yyyy-MM-dd");
            interestStart = DateOnly.ParseExact(interestStart, "yyyy-MM-dd").AddDays(shiftDays).ToString("yyyy-MM-dd");
            notes.Add($"dates moved {shiftDays:+#;-#} days (--shift-to-today)");
        }

        var borrower = new JsonObject
        {
            ["firstName"] = Name(first), ["middleInitial"] = F(m, 51, 1) is { Length: 1 } mi ? mi.ToUpperInvariant() : null,
            ["lastName"] = Name(last), ["dateOfBirth"] = Date(F(m, 178, 8)), ["ssn"] = ssn,
            ["addresses"] = Address(F(m, 61, 30), F(m, 91, 30), F(m, 121, 24), F(m, 151, 2), F(m, 153, 5), F(m, 158, 4)),
            ["phones"] = Phones(F(m, 162, 10)),
        };
        var dlNumber = F(m, 555, 20); var dlState = F(m, 553, 2);
        if (dlNumber.Length > 0 && !dlNumber.Equals("N/A", StringComparison.OrdinalIgnoreCase) && dlState.Length == 2)
            borrower["driverLicense"] = new JsonObject { ["number"] = dlNumber, ["state"] = dlState.ToUpperInvariant() };
        if (F(m, 153, 5).Length != 5 || F(m, 121, 24).Length == 0) notes.Add("borrower has no complete US address");

        // @7: e-mail address
        foreach (var r in app.Of("@7"))
            if (F(r, 9, 256) is { Length: > 0 } email) { borrower["email"] = email.ToLowerInvariant(); break; }

        // @5: up to two references per record (Pegasus takes 0-3)
        var references = new JsonArray();
        foreach (var r in app.Of("@5"))
        {
            AddReference(references, r, 9, 44, 56, 67, 97, 127, 156, 158, 163, 167);
            AddReference(references, r, 177, 212, 224, 235, 265, 295, 324, 326, 331, 335);
        }
        if (references.Count > 3) { notes.Add($"{references.Count} references found, Pegasus takes 3"); while (references.Count > 3) references.RemoveAt(3); }

        var loan = new JsonObject
        {
            ["sourceLoanId"] = sourceLoanId,
            ["lenderCode"] = route?.LenderCode,
            ["loanTypeCode"] = route?.LoanTypeCode,
            ["loanOpenDate"] = open,
            ["originalPrincipalAmount"] = amount,
            ["principalBalance"] = amount,
            ["interestStartDate"] = interestStart,
            ["borrower"] = borrower,
            ["cosigner"] = null,
            ["references"] = references,
        };
        return new Conversion(problems.Count == 0 ? loan : null, label, problems, notes);
    }

    static void AddReference(JsonArray into, string r, int lastAt, int firstAt, int miAt, int l1At, int l2At, int cityAt, int stateAt, int zipAt, int sufAt, int phoneAt)
    {
        var last = F(r, lastAt, 35); var first = F(r, firstAt, 12);
        if (last.Length == 0 || first.Length == 0) return;
        into.Add(new JsonObject
        {
            ["firstName"] = Name(first), ["lastName"] = Name(last),
            ["middleInitial"] = F(r, miAt, 1) is { Length: 1 } mi ? mi.ToUpperInvariant() : null,
            ["addresses"] = Address(F(r, l1At, 30), F(r, l2At, 30), F(r, cityAt, 24), F(r, stateAt, 2), F(r, zipAt, 5), F(r, sufAt, 4)),
            ["phones"] = Phones(F(r, phoneAt, 10)),
        });
    }

    /// <summary>The batch label: product code, the file's batch ID and its creation stamp.</summary>
    public static string BatchId(Cl4File file)
    {
        var h = file.Header ?? "";
        var id = F(h, 11, 12); var stamp = F(h, 23, 8) + F(h, 31, 6);
        var text = $"CL4-{(id.Length > 0 ? id : "FILE")}-{(stamp.Length > 0 ? stamp : DateTime.Now.ToString("yyyyMMddHHmmss"))}";
        return text.Length > 50 ? text[..50] : text;
    }
}
