using Microsoft.EntityFrameworkCore;
using Sls.Application.LoanLoad;
using Sls.Infrastructure;

namespace Sls.Api;

/// <summary>
/// Made-up borrowers and loans for development and the test copy (README, "Sample loans"). Loaded through the real Loan Load
/// service, so they get account and loan numbers, payment terms and pending repayment disclosures like any loaded loan.
/// Everything is fictional: SSNs are 999-00-xxxx (area 999 and group 00 are never issued), phones are 555-01xx, emails are
/// at example.com. The same list every time, so running it again reports the loans as duplicates and adds nothing.
/// </summary>
public static class SampleLoans
{
    public const string AgencyCode = "SAMPLE";
    private const string ClientName = "Sample data (development)";

    private static readonly string[] FirstNames =
    [
        "Avery", "Jordan", "Maria", "Luis", "Priya", "Daniel", "Grace", "Marcus", "Elena", "Tyler", "Sofia", "Andre", "Hannah",
        "Kevin", "Isabel", "Nathan", "Chloe", "Omar", "Rachel", "Wesley", "Mei", "Carlos", "Brianna", "Ethan", "Natalie",
    ];
    private static readonly string[] LastNames =
    [
        "Sampleton", "Garcia", "Nguyen", "Johnson", "Patel", "Okafor", "Martinez", "Kim", "Robinson", "Hernandez", "Walker", "Lopez",
        "Thompson", "Rivera", "Chen", "Brooks", "Ramirez", "Foster", "Alvarez", "Bennett", "Wright", "Castillo", "Hughes", "Ortiz", "Price",
    ];
    private static readonly (string City, string Zip)[] Cities =
    [
        ("Austin", "78701"), ("Houston", "77002"), ("Dallas", "75201"), ("San Antonio", "78205"), ("El Paso", "79901"), ("Lubbock", "79401"),
        ("Waco", "76701"), ("Corpus Christi", "78401"), ("Amarillo", "79101"), ("Tyler", "75701"),
    ];
    private static readonly string[] Streets = ["Oak St", "Maple Ave", "Cedar Ln", "Elm St", "Pecan Dr", "Bluebonnet Way", "Mesquite Rd", "Main St"];

    /// <summary>How many loans each borrower has: mostly 1–2, some 3–4.</summary>
    private static readonly int[] LoanCounts = [1, 2, 3, 1, 2, 4, 1, 2, 2, 3, 1, 2, 1, 3, 2, 1, 4, 2, 1, 2, 3, 1, 2, 1, 4];

    /// <summary>Builds the batch for <paramref name="people"/> borrowers (at most 25) of the given lender's two programs.</summary>
    public static LoanLoadRequest Build(string lenderCode, string fixedProgram, string variableProgram, int people)
    {
        var random = new Random(4471); // the same "random" data every time
        var loans = new List<LoanLoadItem>();
        for (var i = 0; i < Math.Min(people, FirstNames.Length); i++)
        {
            var (city, zip) = Cities[i % Cities.Length];
            var borrower = new PersonDetails
            {
                FirstName = FirstNames[i], MiddleInitial = ((char)('A' + random.Next(26))).ToString(), LastName = LastNames[i],
                DateOfBirth = new DateOnly(1994 + random.Next(9), 1 + random.Next(12), 1 + random.Next(28)),
                Ssn = $"99900{i + 1:D4}",
                Email = $"{FirstNames[i].ToLowerInvariant()}.{LastNames[i].ToLowerInvariant()}@example.com",
                Addresses = [new() { Type = "MAILING", Line1 = $"{100 + random.Next(9800)} {Streets[random.Next(Streets.Length)]}", City = city, StateProvince = "TX", PostalCode = zip }],
                Phones = [new() { Number = $"+151255501{i:D2}", Type = "M" }], // 555-0100 to 0199 are set aside for fiction
            };
            // Every fourth borrower has a cosigner, a parent at the same city.
            PersonDetails? cosigner = i % 4 == 1
                ? new PersonDetails
                {
                    FirstName = i % 8 == 1 ? "Linda" : "Robert", LastName = LastNames[i], DateOfBirth = new DateOnly(1968 + random.Next(8), 1 + random.Next(12), 1 + random.Next(28)),
                    Ssn = $"99900{i + 101:D4}",
                    Addresses = [new() { Type = "MAILING", Line1 = $"{100 + random.Next(9800)} {Streets[random.Next(Streets.Length)]}", City = city, StateProvince = "TX", PostalCode = zip }],
                }
                : null;

            // A borrower's loans: either all on one day (one repayment disclosure) or spread over a few weeks.
            var sameDay = i % 3 != 0;
            var first = new DateOnly(2026, 9, 15).AddDays(random.Next(45));
            for (var n = 0; n < LoanCounts[i]; n++)
            {
                var open = sameDay ? first : first.AddDays(n * 7);
                if (open > new DateOnly(2026, 11, 5)) open = new DateOnly(2026, 11, 5);
                var principal = 1000m * (2 + random.Next(24)) + 250m * random.Next(4);
                var variable = random.Next(3) == 0;
                // Half state their terms (the load raises a payment that wouldn't pay off); half leave it to the program's level payment.
                PaymentTermDetails? term = random.Next(2) == 0 ? null : new PaymentTermDetails
                {
                    NumberOfPayments = new[] { 60, 84, 120 }[random.Next(3)],
                };
                if (term is not null) term.ExpectedPaymentAmount = Math.Max(50m, Math.Ceiling(principal / term.NumberOfPayments!.Value * 1.3m));
                loans.Add(new LoanLoadItem
                {
                    SourceLoanId = $"SAMPLE-{i + 1:D2}-{n + 1}",
                    SourceAccountNumber = $"S{i + 1:D3}-{n + 1}",
                    LenderCode = lenderCode, LoanTypeCode = variable ? variableProgram : fixedProgram,
                    LoanOpenDate = open, InterestStartDate = open,
                    OriginalPrincipalAmount = principal, PrincipalBalance = principal,
                    PaymentTerm = term, Borrower = borrower, Cosigner = n == 0 ? cosigner : null,
                });
            }
        }
        return new LoanLoadRequest { BatchId = "SAMPLE-DATA", Loans = loans };
    }

    /// <summary>Loads the sample batch with its own API client (agency SAMPLE), made the first time.</summary>
    public static async Task<LoanLoadResponse> LoadAsync(IServiceProvider services, int people, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<SlsDbContext>();
        var clients = services.GetRequiredService<ApiClientService>();
        var clientId = await db.ApiClients.Where(c => c.Name == ClientName && c.IsActive).Select(c => (int?)c.ApiClientId).FirstOrDefaultAsync(ct);
        if (clientId is null)
        {
            var key = await clients.CreateAsync(ClientName, AgencyCode, ct);
            clientId = (await clients.AuthenticateAsync(key, ct))!.ApiClientId;
        }
        var request = Build(DevDataSeeder.LenderCode, "DEMOFIX", "DEMOVAR", people);
        return await services.GetRequiredService<LoanLoadService>().LoadAsync(request, clientId.Value, ct);
    }
}
