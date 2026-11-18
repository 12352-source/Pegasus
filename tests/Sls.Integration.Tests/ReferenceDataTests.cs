using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.Reference;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

[Collection(DatabaseCollection.Name)]
public class ReferenceDataTests(DatabaseFixture fixture)
{
    private const int System = AppUser.SystemUserId;
    private static string NewCode() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>A user with U on every field (and add / delete) of the given entities.</summary>
    private Task<int> AddUserAsync(params Type[] entities) => AddUserAsync(entities
        .SelectMany(t => FieldCatalog.Find(t.Name)!.Fields)
        .Select(f => (f.Entity, f.Field, f.MaxAccess)).ToArray());

    private Task<int> AddUserAsync(params (string Entity, string Field, string Access)[] grants) => fixture.AsUser(System, async (_, db) =>
    {
        var login = $"test-{Guid.NewGuid():N}@example.test";
        var user = new AppUser { AdLogin = login, DisplayName = "Tester " + login[5..9] };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = g.Entity, FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    private Task<T> As<T>(int userId, Func<IServiceProvider, Task<T>> action) => fixture.AsUser(userId, (sp, _) => action(sp));

    private static Lender NewLender(string code) => new() { LenderCode = code, LenderName = "Lender " + code, CountryCode = "US" };

    private static LoanProgram NewProgram(string code, int lenderId) => new()
    {
        LoanTypeCode = code, LoanProgramName = "Program " + code, LenderId = lenderId, MinimumPaymentAmount = 50m,
        MaximumRepaymentTermMonths = 120, RateType = RateTypes.Fixed, FixedInterestRate = 5m, DaysToFirstPayment = 30,
        LateFeeType = LateFeeTypes.Fixed, LateFeeValue = 15m, OnTimePaymentPercent = 90m,
    };

    private static VariableRateEntry Entry(string start, string? end, decimal rate) =>
        new() { StartDate = DateOnly.Parse(start), EndDate = end is null ? null : DateOnly.Parse(end), Rate = rate };

    [Fact]
    public async Task Lender_is_added_and_edited_with_only_the_fields_the_user_may_change()
    {
        var full = await AddUserAsync(typeof(Lender));
        var code = NewCode();
        var id = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(code), AchAccountChange.None));

        // This user can change the name but only view the city.
        var limited = await AddUserAsync((nameof(Lender), nameof(Lender.LenderName), AccessLevels.Update),
                                         (nameof(Lender), nameof(Lender.City), AccessLevels.Inquiry));
        await As(limited, async sp =>
        {
            var service = sp.GetRequiredService<LenderService>();
            var lender = (await service.GetAsync(id))!;
            lender.LenderName = "  Renamed  ";
            lender.City = "Ignored"; // a read-only box; not copied, so the save isn't refused
            return await service.SaveAsync(lender, AchAccountChange.None);
        });

        var saved = (await As(System, sp => sp.GetRequiredService<LenderService>().GetAsync(id)))!;
        Assert.Equal(("Renamed", null, limited), (saved.LenderName, saved.City, saved.UpdatedByUserId));
    }

    [Fact]
    public async Task Lender_code_cannot_change_after_it_is_added()
    {
        var full = await AddUserAsync(typeof(Lender));
        var code = NewCode();
        var id = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(code), AchAccountChange.None));

        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(Lender), nameof(Lender.LenderCode)));
        await Assert.ThrowsAsync<FieldPermissionException>(() => fixture.AsUser(full, async db =>
        {
            var lender = await db.Lenders.SingleAsync(l => l.LenderId == id);
            lender.LenderCode = NewCode();
            await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task Lender_values_are_validated()
    {
        var full = await AddUserAsync(typeof(Lender));
        var lender = NewLender(NewCode());
        lender.AchRoutingNumber = "021000022";
        lender.Metro2ReporterPhone = "512-555-0100";
        lender.AchRateDiscount = 0.1234567m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(lender, new AchAccountChange(false, "12"))));

        Assert.Contains(ex.Problems, p => p.Contains("routing number"));
        Assert.Contains(ex.Problems, p => p.Contains("reporter phone"));
        Assert.Contains(ex.Problems, p => p.Contains("ACH account number"));
        Assert.Contains(ex.Problems, p => p.Contains("6 decimal places"));
    }

    [Theory]
    [InlineData(@"..\..\x")]
    [InlineData("A/B")]
    [InlineData("A B")]
    public async Task A_lender_code_can_only_have_letters_digits_hyphens_and_underscores(string code)
    {
        var full = await AddUserAsync(typeof(Lender));
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(code), AchAccountChange.None)));
        Assert.Contains(ex.Problems, p => p.Contains("letters, digits, - and _"));
    }

    [Fact]
    public async Task Ach_account_number_is_encrypted_masked_and_never_audited_in_full()
    {
        var full = await AddUserAsync(typeof(Lender));
        var id = await As(full, sp => sp.GetRequiredService<LenderService>()
            .SaveAsync(NewLender(NewCode()), new AchAccountChange(false, "123456789012")));

        var (stored, masked) = await As(full, async sp =>
        {
            var service = sp.GetRequiredService<LenderService>();
            var lender = (await service.GetAsync(id))!;
            return (lender.AchAccountNumber!, service.MaskedAchAccountNumber(lender));
        });
        Assert.Equal("•••• 9012", masked);
        Assert.DoesNotContain("123456789012", global::System.Text.Encoding.UTF8.GetString(stored));

        var audit = await fixture.AsUser(System, (_, db) => db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == "Lenders" && a.RecordKey == id.ToString() && a.FieldName == nameof(Lender.AchAccountNumber)).ToListAsync());
        Assert.Equal("***", Assert.Single(audit).NewValue);
    }

    [Fact]
    public async Task Two_people_saving_the_same_lender_is_caught()
    {
        var full = await AddUserAsync(typeof(Lender));
        var id = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var first = (await As(full, sp => sp.GetRequiredService<LenderService>().GetAsync(id)))!;
        var second = (await As(full, sp => sp.GetRequiredService<LenderService>().GetAsync(id)))!;

        first.LenderName = "First";
        await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(first, AchAccountChange.None));
        second.LenderName = "Second";
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(second, AchAccountChange.None)));
        Assert.Equal(ValidationException.ChangedByOthers, ex.Message);
    }

    [Fact]
    public async Task Reporting_programs_need_the_lenders_core_Metro2_fields()
    {
        var full = await AddUserAsync(typeof(Lender), typeof(LoanProgram));
        var lenderId = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var program = NewProgram(NewCode(), lenderId);
        program.ReportToCreditBureaus = true;
        program.Metro2PortfolioType = "I";
        program.Metro2AccountType = "12";

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, async sp => { await sp.GetRequiredService<LoanProgramService>().SaveAsync(program, isNew: true); return 0; }));
        Assert.Contains("identification number", ex.Message);

        await As(full, async sp =>
        {
            var lenders = sp.GetRequiredService<LenderService>();
            var lender = (await lenders.GetAsync(lenderId))!;
            lender.Metro2IdentificationNumber = "FURN123";
            lender.Metro2ReporterPhone = "5125550100";
            lender.Metro2ProgramDate = new DateOnly(2026, 1, 1);
            lender.Metro2EquifaxProgramId = "EQ1";
            await lenders.SaveAsync(lender, AchAccountChange.None);
            await sp.GetRequiredService<LoanProgramService>().SaveAsync(program, isNew: true);
            return 0;
        });

        // Now that a program reports, the lender can't drop a required field.
        var blanked = await As(full, async sp =>
        {
            var lenders = sp.GetRequiredService<LenderService>();
            var lender = (await lenders.GetAsync(lenderId))!;
            lender.Metro2EquifaxProgramId = "";
            return await Assert.ThrowsAsync<ValidationException>(() => lenders.SaveAsync(lender, AchAccountChange.None));
        });
        Assert.Contains("bureau program ID", blanked.Message);
    }

    [Fact]
    public async Task Late_fee_rule_is_validated()
    {
        var full = await AddUserAsync(typeof(Lender), typeof(LoanProgram));
        var lenderId = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var program = NewProgram(NewCode(), lenderId);
        program.LateFeeType = LateFeeTypes.Percent;
        program.LateFeeValue = 150m;
        program.LateFeeMinimum = 25m;
        program.LateFeeMaximum = 5m;

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, async sp => { await sp.GetRequiredService<LoanProgramService>().SaveAsync(program, isNew: true); return 0; }));
        Assert.Contains(ex.Problems, p => p.Contains("at most 100"));
        Assert.Contains(ex.Problems, p => p.Contains("maximum can't be less"));
    }

    [Fact]
    public async Task A_program_needs_the_rate_for_its_rate_type()
    {
        var full = await AddUserAsync(typeof(Lender), typeof(LoanProgram));
        var lenderId = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var programs = (Func<LoanProgram, Task<ValidationException>>)(p =>
            Assert.ThrowsAsync<ValidationException>(() => As(full, async sp => { await sp.GetRequiredService<LoanProgramService>().SaveAsync(p, isNew: true); return 0; })));

        var fixedWithoutRate = NewProgram(NewCode(), lenderId);
        fixedWithoutRate.FixedInterestRate = null;
        Assert.Contains("fixed interest rate", (await programs(fixedWithoutRate)).Message);

        var zeroRate = NewProgram(NewCode(), lenderId);
        zeroRate.FixedInterestRate = 0m;
        Assert.Contains("Zero rate allowed", (await programs(zeroRate)).Message);

        var variableWithoutSchedule = NewProgram(NewCode(), lenderId);
        variableWithoutSchedule.RateType = RateTypes.Variable;
        variableWithoutSchedule.FixedInterestRate = null;
        Assert.Contains("rate schedule", (await programs(variableWithoutSchedule)).Message);

        var both = NewProgram(NewCode(), lenderId);
        both.RateType = RateTypes.Variable;
        Assert.Contains("doesn't have a fixed rate", (await programs(both)).Message);
    }

    [Fact]
    public async Task Late_schedule_steps_check_duplicates_and_template_channel()
    {
        var full = await AddUserAsync(typeof(Lender), typeof(LoanProgram), typeof(LoanProgramDelinquencyStep));
        var templateCode = "T" + NewCode();
        await fixture.AsUser(System, async db =>
        {
            db.CorrespondenceTemplates.Add(new CorrespondenceTemplate
            {
                TemplateCode = templateCode, Channel = CorrespondenceChannels.Email, Subject = "Late",
                Body = "{AccountNumber} {RoleCode} {LoanNumber}",
            });
            await db.SaveChangesAsync();
        });
        var lenderId = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var code = NewCode();

        await As(full, async sp =>
        {
            var programs = sp.GetRequiredService<LoanProgramService>();
            await programs.SaveAsync(NewProgram(code, lenderId), isNew: true);
            await programs.SaveStepAsync(new() { LoanTypeCode = code, DaysLate = 10, ActionCode = DelinquencyActionCodes.Email, TemplateCode = templateCode });

            var duplicate = await Assert.ThrowsAsync<ValidationException>(() =>
                programs.SaveStepAsync(new() { LoanTypeCode = code, DaysLate = 10, ActionCode = DelinquencyActionCodes.Email }));
            Assert.Contains("already", duplicate.Message);

            var wrongChannel = await Assert.ThrowsAsync<ValidationException>(() =>
                programs.SaveStepAsync(new() { LoanTypeCode = code, DaysLate = 20, ActionCode = DelinquencyActionCodes.Letter, TemplateCode = templateCode }));
            Assert.Contains("needs a late letter template", wrongChannel.Message);
            return 0;
        });
    }

    [Fact]
    public async Task Lender_with_programs_cannot_be_deleted()
    {
        var full = await AddUserAsync(typeof(Lender), typeof(LoanProgram));
        var lenderId = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        await As(full, async sp => { await sp.GetRequiredService<LoanProgramService>().SaveAsync(NewProgram(NewCode(), lenderId), isNew: true); return 0; });

        var lender = (await As(full, sp => sp.GetRequiredService<LenderService>().GetAsync(lenderId)))!;
        await Assert.ThrowsAsync<ValidationException>(() =>
            As(full, async sp => { await sp.GetRequiredService<LenderService>().DeleteAsync(lenderId, lender.RowVersion); return 0; }));
    }

    [Fact]
    public async Task Rate_entries_must_not_overlap_or_leave_gaps()
    {
        var full = await AddUserAsync(typeof(VariableRateSchedule), typeof(VariableRateEntry));
        var schedule = new VariableRateSchedule { Label = "Test " + NewCode(), Entries = [Entry("2026-01-01", "2026-06-30", 5m), Entry("2026-07-05", null, 5.125m)] };

        var gap = await Assert.ThrowsAsync<ValidationException>(() => As(full, sp => sp.GetRequiredService<VariableRateService>().SaveAsync(schedule)));
        Assert.Contains("2026-07-01 to 2026-07-04", gap.Message);

        schedule.Entries[1].StartDate = new DateOnly(2026, 6, 1);
        var overlap = await Assert.ThrowsAsync<ValidationException>(() => As(full, sp => sp.GetRequiredService<VariableRateService>().SaveAsync(schedule)));
        Assert.Contains("overlaps", overlap.Message);
    }

    [Fact]
    public async Task Ending_the_current_rate_and_adding_the_next_is_one_save_and_shows_in_history()
    {
        var full = await AddUserAsync(typeof(VariableRateSchedule), typeof(VariableRateEntry));
        var label = "Test " + NewCode();
        var id = await As(full, sp => sp.GetRequiredService<VariableRateService>().SaveAsync(
            new VariableRateSchedule { Label = label, Entries = [Entry("2026-01-01", "2026-06-30", 5m), Entry("2026-07-01", null, 5.125m)] }));

        await As(full, async sp =>
        {
            var rates = sp.GetRequiredService<VariableRateService>();
            var schedule = (await rates.GetAsync(id))!;
            schedule.Entries.RemoveAt(0);                                  // drop the oldest entry
            schedule.Entries[0].EndDate = new DateOnly(2026, 12, 31);       // end the current rate
            schedule.Entries.Add(Entry("2027-01-01", null, 4.875m));        // and start the next
            return await rates.SaveAsync(schedule);
        });

        var saved = (await As(full, sp => sp.GetRequiredService<VariableRateService>().GetAsync(id)))!;
        Assert.Equal([(new DateOnly(2026, 7, 1), 5.125m), (new DateOnly(2027, 1, 1), 4.875m)],
                     saved.Entries.Select(e => (e.StartDate, e.Rate)).ToList());

        var history = await As(full, sp => sp.GetRequiredService<AuditHistoryService>().GetAsync(
            typeof(VariableRateSchedule), AuditHistoryService.FormatKey(id), label,
            [new HistoryChild(typeof(VariableRateEntry), nameof(VariableRateEntry.VariableRateScheduleId), "Rate entry")]));
        Assert.Contains(history, h => h.Action == "Deleted" && h.Field == "Rate" && h.OldValue == "5.000000");
        Assert.Contains(history, h => h.Action == "Added" && h.Field == "Rate" && h.NewValue == "4.875000");
        Assert.Contains(history, h => h.Action == "Changed" && h.Field == "End Date" && h.NewValue == "2026-12-31");
    }

    [Fact]
    public async Task History_leaves_out_fields_the_user_cannot_see()
    {
        var full = await AddUserAsync(typeof(Lender));
        var id = await As(full, sp => sp.GetRequiredService<LenderService>().SaveAsync(NewLender(NewCode()), AchAccountChange.None));
        var viewer = await AddUserAsync((nameof(Lender), nameof(Lender.LenderName), AccessLevels.Inquiry));

        var history = await As(viewer, sp => sp.GetRequiredService<AuditHistoryService>().GetAsync(typeof(Lender), id.ToString(), "Lender"));
        Assert.All(history, h => Assert.Equal("Lender Name", h.Field));
        Assert.NotEmpty(history);
    }

    [Fact]
    public async Task Program_list_shows_the_fixed_rate_or_the_schedules_rate_today()
    {
        var fixedCode = NewCode();
        var variableCode = NewCode();
        var expiredCode = NewCode();
        var (currentId, expiredId) = await fixture.AsUser(System, async (sp, db) =>
        {
            var today = sp.GetRequiredService<Sls.Application.Servicing.BusinessClock>().Today;
            var current = new VariableRateSchedule { VariableRateScheduleId = Guid.NewGuid(), Label = "Current " + NewCode() };
            current.Entries.Add(new VariableRateEntry { StartDate = today.AddDays(-30), EndDate = today.AddDays(-1), Rate = 4m });
            current.Entries.Add(new VariableRateEntry { StartDate = today, Rate = 6.5m });
            var expired = new VariableRateSchedule { VariableRateScheduleId = Guid.NewGuid(), Label = "Expired " + NewCode() };
            expired.Entries.Add(new VariableRateEntry { StartDate = today.AddDays(-30), EndDate = today.AddDays(-1), Rate = 4m });
            var lender = NewLender(NewCode());
            db.AddRange(current, expired, lender);
            await db.SaveChangesAsync();

            var fixedProgram = NewProgram(fixedCode, lender.LenderId);
            fixedProgram.FixedInterestRate = 5.125m;
            LoanProgram Variable(string code, Guid scheduleId)
            {
                var p = NewProgram(code, lender.LenderId);
                p.RateType = RateTypes.Variable;
                p.FixedInterestRate = null;
                p.VariableRateScheduleId = scheduleId;
                return p;
            }
            db.AddRange(fixedProgram, Variable(variableCode, current.VariableRateScheduleId), Variable(expiredCode, expired.VariableRateScheduleId));
            await db.SaveChangesAsync();
            return (current.VariableRateScheduleId, expired.VariableRateScheduleId);
        });

        await fixture.AsUser(System, async (sp, _) =>
        {
            var programs = sp.GetRequiredService<LoanProgramService>();
            var rows = (await programs.SearchAsync(null)).ToDictionary(r => r.LoanTypeCode);
            Assert.Equal(5.125m, rows[fixedCode].RateToday);
            Assert.Equal(6.5m, rows[variableCode].RateToday);
            Assert.Null(rows[expiredCode].RateToday);

            var today = await programs.RateTodayAsync(currentId);
            Assert.Equal((6.5m, today.Today, (DateOnly?)null), (today.Rate!.Value, today.Since!.Value, today.Until));
            Assert.Null((await programs.RateTodayAsync(expiredId)).Rate);
            return 0;
        });
    }

    [Fact]
    public async Task Field_help_script_loads_known_fields_and_can_be_run_again()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "db", "field-help.sql"));

        var (rows, fields) = await fixture.AsUser(System, async (_, db) =>
        {
            db.FieldHelp.Add(new FieldHelp { EntityName = "Lender", FieldName = "NoLongerInTheScript", HelpText = "Stale" });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(script);
            await db.Database.ExecuteSqlRawAsync(script); // running it twice changes nothing
            var fields = db.Model.GetEntityTypes().SelectMany(e => e.GetProperties().Select(p => new FieldKey(e.ClrType.Name, p.Name))).ToHashSet();
            return (await db.FieldHelp.AsNoTracking().ToListAsync(), fields);
        });

        // Every row names a real field (a typo would never show), and rows not in the script are removed.
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(fields.Contains(new(r.EntityName, r.FieldName)), $"{r.EntityName}.{r.FieldName} isn't a field"));
        Assert.All(rows, r => Assert.InRange(r.HelpText.Length, 1, FieldHelp.MaxLength));
        Assert.DoesNotContain(rows, r => r.FieldName == "NoLongerInTheScript");

        var help = await fixture.AsUser(System, (sp, _) => sp.GetRequiredService<FieldHelpService>().GetAsync());
        Assert.StartsWith("How much of the scheduled payment", help.Find(nameof(LoanProgram), nameof(LoanProgram.OnTimePaymentPercent)));
        Assert.Null(help.Find(nameof(Person), nameof(Person.AccountNumber))); // system-assigned, so nothing to explain about input
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ScholarshipLoanServicing.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Can't find the repository folder.");
    }
}
