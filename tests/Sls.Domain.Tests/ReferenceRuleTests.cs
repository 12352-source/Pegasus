using Sls.Domain;

namespace Sls.Domain.Tests;

public class ReferenceRuleTests
{
    [Theory]
    [InlineData("011000015", true)]   // Federal Reserve Bank of Boston
    [InlineData("021000021", true)]   // JPMorgan Chase
    [InlineData("021000022", false)]  // one digit off
    [InlineData("02100002", false)]   // too short
    [InlineData("02100002A", false)]
    [InlineData(null, false)]
    public void Routing_numbers_are_checksum_validated(string? number, bool valid) =>
        Assert.Equal(valid, BankNumbers.IsValidRoutingNumber(number));

    [Theory]
    [InlineData("1234", true)]
    [InlineData("12345678901234567", true)]
    [InlineData("123", false)]
    [InlineData("123456789012345678", false)]
    [InlineData("1234-5678", false)]
    public void Account_numbers_are_4_to_17_digits(string number, bool valid) =>
        Assert.Equal(valid, BankNumbers.IsValidAccountNumber(number));

    [Fact]
    public void Metro2_core_lender_fields_are_required_for_reporting()
    {
        var lender = new Lender { LenderCode = "X", LenderName = "X" };
        Assert.Equal(4, Metro2Rules.MissingLenderFields(lender).Count);

        lender.Metro2IdentificationNumber = "123456";
        lender.Metro2ReporterPhone = "5125550100";
        lender.Metro2ProgramDate = new DateOnly(2026, 1, 1);
        lender.Metro2ExperianProgramId = "ABCDE"; // one bureau is enough
        Assert.Empty(Metro2Rules.MissingLenderFields(lender));
    }

    [Theory]
    [InlineData("2026-11-01", 30, "2026-12-01")]
    [InlineData("2026-10-31", 30, "2026-12-01")] // Nov 30 → Dec 1
    [InlineData("2026-12-31", 29, "2027-02-01")] // Jan 29 → Feb 1, across the year end
    [InlineData("2028-01-30", 30, "2028-03-01")] // Feb 29 in a leap year → Mar 1
    [InlineData("2026-01-01", 27, "2026-01-28")] // the 28th stays
    public void First_due_dates_fall_on_day_1_to_28(string start, int days, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), DueDates.FirstDueDate(DateOnly.Parse(start), days));

    [Theory]
    [InlineData("78701", true)]
    [InlineData("78701-1234", true)]
    [InlineData("7870", false)]
    [InlineData("78701 1234", false)]
    public void Us_zip_codes(string zip, bool valid) => Assert.Equal(valid, ContactRules.IsUsZip(zip));

    [Theory]
    [InlineData("+15125550100", true)]
    [InlineData("5125550100", false)]
    [InlineData("+0123456789", false)]
    [InlineData("+1 512 555 0100", false)]
    public void Phone_numbers_are_international_form(string number, bool valid) => Assert.Equal(valid, ContactRules.IsPhoneNumber(number));

    private static VariableRateEntry Entry(string start, string? end, decimal rate = 5m) =>
        new() { StartDate = DateOnly.Parse(start), EndDate = end is null ? null : DateOnly.Parse(end), Rate = rate };

    [Fact]
    public void Back_to_back_entries_are_accepted_in_any_order()
    {
        var problems = VariableRateRules.FindProblems(
        [
            Entry("2026-07-01", null),
            Entry("2026-01-01", "2026-06-30"),
            Entry("2025-01-01", "2025-12-31"),
        ]);
        Assert.Empty(problems);
    }

    [Fact]
    public void Overlapping_entries_are_refused()
    {
        var problem = Assert.Single(VariableRateRules.FindProblems([Entry("2026-01-01", "2026-07-15"), Entry("2026-07-01", null)]));
        Assert.Contains("overlaps", problem);
    }

    [Fact]
    public void An_open_ended_entry_that_is_not_last_overlaps()
    {
        var problem = Assert.Single(VariableRateRules.FindProblems([Entry("2026-01-01", null), Entry("2026-07-01", null)]));
        Assert.Contains("has no end date", problem);
    }

    [Fact]
    public void Gaps_are_refused_and_name_the_missing_days()
    {
        var problem = Assert.Single(VariableRateRules.FindProblems([Entry("2026-01-01", "2026-06-30"), Entry("2026-07-05", null)]));
        Assert.Contains("2026-07-01 to 2026-07-04", problem);
    }

    [Fact]
    public void Leap_day_counts_as_a_day()
    {
        Assert.Empty(VariableRateRules.FindProblems([Entry("2028-01-01", "2028-02-29"), Entry("2028-03-01", null)]));
        Assert.Single(VariableRateRules.FindProblems([Entry("2028-01-01", "2028-02-28"), Entry("2028-03-01", null)]));
    }

    [Fact]
    public void End_before_start_and_negative_rates_are_refused()
    {
        Assert.Equal(2, VariableRateRules.FindProblems([Entry("2026-07-01", "2026-06-01", -1m)]).Count);
    }

    private static Lender NachaLender() => new()
    {
        LenderCode = "X", LenderName = "X", AchImmediateDestination = "021000021", AchImmediateDestinationName = "Chase",
        AchImmediateOrigin = "1234567890", AchImmediateOriginName = "Demo lender", AchOriginatingDfiId = "02100002",
        AchCompanyName = "Demo lender", AchCompanyId = "1234567890", AchCompanyEntryDescription = "loan pymt",
    };

    [Fact]
    public void Nacha_text_is_capitalised_and_a_complete_lender_has_nothing_missing()
    {
        var lender = NachaLender();
        Assert.Empty(NachaRules.Normalize(lender));
        Assert.Equal(("CHASE", "LOAN PYMT"), (lender.AchImmediateDestinationName, lender.AchCompanyEntryDescription));
        Assert.Empty(NachaRules.MissingLenderFields(lender));
        Assert.Equal(8, NachaRules.MissingLenderFields(new Lender()).Count);
    }

    [Fact]
    public void Nacha_settings_are_checked_against_each_other()
    {
        var lender = NachaLender();
        lender.AchImmediateDestination = "021000022"; // bad check digit
        lender.AchOriginatingDfiId = "0210000";        // 7 digits
        lender.AchCompanyName = "Demo_lender";         // _ isn't allowed in NACHA text
        Assert.Equal(3, NachaRules.Normalize(lender).Count);

        // A balanced file has a credit (needs 200, mixed) to the lender's own account (needs it on file).
        lender = NachaLender();
        lender.AchBalancedFile = true;
        Assert.Equal(2, NachaRules.Normalize(lender).Count);
        lender.AchServiceClassCode = AchServiceClasses.Mixed;
        lender.AchRoutingNumber = "021000021";
        lender.AchAccountNumber = [1, 2, 3];
        Assert.Empty(NachaRules.Normalize(lender));

        lender.AchPrenoteWaitDays = 2; // NACHA minimum is 3
        Assert.Single(NachaRules.Normalize(lender));
    }
}
