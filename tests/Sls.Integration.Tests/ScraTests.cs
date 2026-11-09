using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.LoanLoad;
using Sls.Application.Scra;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>SCRA checks with the Department of Defense (Q-105; HELMS SCRACERT / SCRARETURN).</summary>
[Collection(DatabaseCollection.Name)]
public class ScraTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static string NewSsn() => Random.Shared.NextInt64(100_000_000, 899_999_999).ToString();

    private sealed record Borrower(int PersonId, string AccountNumber, string Ssn);

    /// <summary>A borrower on an active loan, loaded through the loan load API.</summary>
    private async Task<Borrower> LoadBorrowerAsync(string lenderCode, string typeCode)
    {
        var (sourceId, ssn) = ("SCRA-" + NewCode(), NewSsn());
        var result = await fixture.AsUser(System, async (sp, _) =>
        {
            var keys = sp.GetRequiredService<ApiClientService>();
            var client = await keys.AuthenticateAsync(await keys.CreateAsync("Scra " + NewCode(), "SCR"));
            return await sp.GetRequiredService<LoanLoadService>().LoadAsync(new LoanLoadRequest
            {
                BatchId = "SCRA",
                Loans =
                [
                    new()
                    {
                        SourceLoanId = sourceId, LenderCode = lenderCode, LoanTypeCode = typeCode, LoanOpenDate = new(2026, 10, 1),
                        OriginalPrincipalAmount = 1000m, PrincipalBalance = 1000m, InterestStartDate = new(2026, 10, 1),
                        PaymentTerm = new() { ExpectedPaymentAmount = 100m, NumberOfPayments = 12 },
                        Borrower = new()
                        {
                            FirstName = "Sam", LastName = "Soldier", DateOfBirth = new(1997, 4, 5), Ssn = ssn,
                            Addresses = [new() { Line1 = "1 Base Rd", City = "Austin", StateProvince = "TX", PostalCode = "78701" }],
                        },
                    },
                ],
            }, client!.ApiClientId);
        });
        Assert.Equal(LoanLoadStatuses.Loaded, result.Results[0].Status);
        return await fixture.AsUser(System, (_, db) => db.LoanParties
            .Where(p => p.Loan.SourceLoanId == sourceId && p.Role == PartyRoles.Borrower)
            .Select(p => new Borrower(p.PersonId, p.Person.AccountNumber, ssn)).SingleAsync());
    }

    private async Task<(string Lender, string Type)> NewProgramAsync()
    {
        var (lender, type) = (NewCode(), NewCode());
        await fixture.AsUser(System, async db =>
        {
            var l = new Lender { LenderCode = lender, LenderName = "SCRA test" };
            db.AddRange(l, new LoanProgram
            {
                LoanTypeCode = type, LoanProgramName = "SCRA test", Lender = l, MinimumPaymentAmount = 10m, MaximumRepaymentTermMonths = 120,
                RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30, LateFeeType = LateFeeTypes.None, OnTimePaymentPercent = 90m,
            });
            await db.SaveChangesAsync();
        });
        return (lender, type);
    }

    private Task<T> Scra<T>(int user, Func<ScraCheckService, Task<T>> call) => fixture.AsUser(user, (sp, _) => call(sp.GetRequiredService<ScraCheckService>()));

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"scra-{Guid.NewGuid():N}@example.test", DisplayName = "Scra tester" };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    /// <summary>A DMDC return line, field by field as HELMS's copybook SLCFSRT3 (184 characters).</summary>
    private static string ReturnLine(string ssn, string customerId, string flags, string start = "20240301") =>
        ssn + "19970405" + "SOLDIER".PadRight(26) + "SAM".PadRight(20) + customerId.PadRight(28) + "20261109"
        + " " + flags + "00000000" + "1" + "9" + "20261110" + start + "00000000" + "00000000" + "AR" + "  " + new string(' ', 20) + "CERT123456789AB";

    [Fact]
    public async Task A_check_sends_borrowers_and_the_return_saves_each_answer_on_the_person()
    {
        var (lender, type) = await NewProgramAsync();
        var soldier = await LoadBorrowerAsync(lender, type);
        var civilian = await LoadBorrowerAsync(lender, type);

        var made = await Scra(System, s => s.MakeAsync());
        var customerId = (Borrower b) => ScraFiles.CustomerRecordId(made.ScraCheckId, b.AccountNumber);

        // The request file: built from the encrypted SSNs, ending EOF, and each person's SSN view is audited.
        var file = await Scra(System, s => s.RequestFileAsync(made.ScraCheckId, 1));
        var lines = Encoding.ASCII.GetString(file.Content).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(ScraFiles.EndOfFile, lines[^1]);
        var soldierLine = Assert.Single(lines, l => l.Contains(customerId(soldier)));
        Assert.Equal(ScraFiles.RequestLength, soldierLine.Length);
        Assert.StartsWith(soldier.Ssn + "19970405SOLDIER", soldierLine);
        var reveals = await fixture.AsUser(System, (_, db) => db.AuditLogs.CountAsync(a =>
            a.Action == AuditActions.Reveal && a.FieldName == nameof(Person.Ssn) && a.RecordKey == soldier.PersonId.ToString()));
        Assert.Equal(1, reveals);

        // DMDC's return: one on active duty, one not, one whose SSN doesn't match, one we never sent.
        var returned = string.Join("\r\n",
            ReturnLine(soldier.Ssn, customerId(soldier), "YNN", start: "20240301"),
            ReturnLine(civilian.Ssn, customerId(civilian), "NNN", start: "00000000"),
            ReturnLine("999999999", customerId(civilian), "YNN"),
            ReturnLine(soldier.Ssn, "SCRA999999-0000000000", "YNN"),
            "EOF");
        var loaded = await Scra(System, s => s.LoadReturnAsync(made.ScraCheckId, new MemoryStream(Encoding.ASCII.GetBytes(returned))));
        Assert.Equal((4, 1), (loaded.RecordsRead, loaded.Military));
        Assert.Equal(2, loaded.Problems.Count);
        Assert.Contains(loaded.Problems, p => p.Contains("SSN doesn't match"));
        Assert.Contains(loaded.Problems, p => p.Contains("borrower not found"));
        Assert.All(loaded.Problems, p => Assert.DoesNotContain("999999999", p)); // no SSNs in messages

        // Saved on the person; the report says the service began before the loan opened.
        var latest = (await Scra(System, s => s.LatestForPersonAsync(soldier.PersonId)))!;
        Assert.Equal((ScraOutcomes.Military, "Y", new DateOnly(2024, 3, 1), "CERT123456789AB"),
            (latest.Result.Outcome, latest.Result.ActiveDuty, latest.Result.ActiveDutyStartDate, latest.Result.CertificateId));
        Assert.Equal(ScraOutcomes.None, (await Scra(System, s => s.LatestForPersonAsync(civilian.PersonId)))!.Result.Outcome);
        var report = (await Scra(System, s => s.ReportAsync(made.ScraCheckId)))!;
        Assert.False(Assert.Single(report.People, p => p.PersonId == soldier.PersonId).ServiceBeganAfterLoanOpened);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(ScraCheckPdf.Build(report, "America/Chicago", DateTime.Now), 0, 4));
        var csv = Encoding.UTF8.GetString(ScraCheckService.Csv(report));
        Assert.DoesNotContain(soldier.Ssn, csv);
        Assert.Contains("***-**-" + soldier.Ssn[^4..], csv);

        // Once returned: no more downloads, and loading the same file again changes nothing.
        await Assert.ThrowsAsync<ValidationException>(() => Scra(System, s => s.RequestFileAsync(made.ScraCheckId, 1)));
        var again = await Scra(System, s => s.LoadReturnAsync(made.ScraCheckId, new MemoryStream(Encoding.ASCII.GetBytes(returned))));
        Assert.Equal((0, 2), (again.Saved, again.AlreadyLoaded));
    }

    [Fact]
    public async Task Making_a_file_needs_SSN_access_and_loading_a_return_needs_update_access()
    {
        var (lender, type) = await NewProgramAsync();
        await LoadBorrowerAsync(lender, type);
        var viewer = await AddUserAsync((nameof(ScraCheckPerson), nameof(ScraCheckPerson.Outcome), AccessLevels.Inquiry));
        var maker = await AddUserAsync((nameof(ScraCheck), FieldCatalog.CreateField, AccessLevels.Update));

        Assert.NotNull(await Scra(viewer, s => s.ListAsync()));
        await Assert.ThrowsAsync<FieldPermissionException>(() => Scra(viewer, s => s.MakeAsync()));
        await Assert.ThrowsAsync<FieldPermissionException>(() => Scra(maker, s => s.MakeAsync())); // can't see SSNs
        var made = await Scra(System, s => s.MakeAsync());
        await Assert.ThrowsAsync<FieldPermissionException>(() =>
            Scra(viewer, s => s.LoadReturnAsync(made.ScraCheckId, new MemoryStream(Encoding.ASCII.GetBytes("EOF")))));
    }
}
