using Sls.Domain;

namespace Sls.Domain.Tests;

/// <summary>The DMDC SCRA files, against HELMS's copybooks SLCFSRQ3 (request) and SLCFSRT3 (return).</summary>
public class ScraFileTests
{
    [Fact]
    public void A_request_record_is_119_characters_in_the_copybook_positions()
    {
        var line = ScraFiles.RequestLine(new ScraRequestRecord("123456789", new DateOnly(1997, 4, 5), "O'Brien-Núñez", "José", "SCRA000012-0000000018",
            new DateOnly(2026, 11, 9), "q"));

        Assert.Equal(ScraFiles.RequestLength, line.Length);
        Assert.Equal("123456789", line[0..9]);
        Assert.Equal("19970405", line[9..17]);
        Assert.Equal("O'BRIEN-NUNEZ".PadRight(26), line[17..43]);  // upper case, accents dropped
        Assert.Equal("JOSE".PadRight(20), line[43..63]);
        Assert.Equal("SCRA000012-0000000018".PadRight(28), line[63..91]);
        Assert.Equal("20261109", line[91..99]);
        Assert.Equal("Q".PadRight(20), line[99..119]);
    }

    [Fact]
    public void A_missing_birth_date_is_spaces_and_long_names_are_cut()
    {
        var line = ScraFiles.RequestLine(new ScraRequestRecord("123456789", null, new string('A', 30), "B", "ID", new DateOnly(2026, 11, 9), null));
        Assert.Equal(new string(' ', 8), line[9..17]);
        Assert.Equal(new string('A', 26), line[17..43]);
        Assert.Equal(ScraFiles.RequestLength, line.Length);
        Assert.Throws<ArgumentException>(() => ScraFiles.RequestLine(new ScraRequestRecord("12345678", null, "A", "B", "ID", new DateOnly(2026, 11, 9), null)));
    }

    [Fact]
    public void The_customer_record_id_has_the_check_and_account_but_no_ssn() =>
        Assert.Equal("SCRA000012-0000000018", ScraFiles.CustomerRecordId(12, "0000000018"));

    /// <summary>A return line built field by field from SLCFSRT3.</summary>
    internal static string ReturnLine(string ssn, string customerId, string flags, string error = "9", string start = "20240301", string end = "00000000",
        string callUpStart = "00000000", string callUpEnd = "00000000", string component = "AR", string certificate = "CERT123456789AB") =>
        ssn + "19970405" + "SMOKETEST".PadRight(26) + "SAM".PadRight(20) + customerId.PadRight(28) + "20261109"
        + " " + flags + end + "1" + error + "20261110" + start + callUpStart + callUpEnd + component + "  " + "Q".PadRight(20) + certificate;

    [Fact]
    public void A_return_record_is_read_from_the_copybook_positions()
    {
        var line = ReturnLine("123456789", "SCRA000012-0000000018", "YNN", end: "20270101", callUpStart: "20270601", callUpEnd: "20271231");
        Assert.Equal(ScraFiles.ReturnLength, line.Length);

        var r = ScraFiles.ReadReturnLine(line)!;
        Assert.Equal(("123456789", "SCRA000012-0000000018", new DateOnly(2026, 11, 9)), (r.Ssn, r.CustomerRecordId, r.StatusDate));
        Assert.Equal(("Y", "N", "N"), (r.ActiveDuty, r.LeftActiveDuty, r.FutureCallUp));
        Assert.Equal((new DateOnly(2024, 3, 1), new DateOnly(2027, 1, 1)), (r.ActiveDutyStartDate, r.ActiveDutyEndDate));
        Assert.Equal((new DateOnly(2027, 6, 1), new DateOnly(2027, 12, 31)), (r.CallUpStartDate, r.CallUpEndDate));
        Assert.Equal(("1", "9", new DateOnly(2026, 11, 10)), (r.MatchCode, r.ErrorCode, r.MatchedOn));
        Assert.Equal(("AR", "", "CERT123456789AB"), (r.ServiceComponent, r.CallUpServiceComponent, r.CertificateId));
        Assert.Equal(ScraOutcomes.Military, r.Outcome);
    }

    [Theory]
    [InlineData("YNN", "9", ScraOutcomes.Military)]
    [InlineData("NYN", "9", ScraOutcomes.Military)] // left active duty within 367 days
    [InlineData("NNY", "9", ScraOutcomes.Military)] // notified of a future call-up
    [InlineData("NNN", "9", ScraOutcomes.None)]
    [InlineData("ZZZ", "9", ScraOutcomes.None)]     // HELMS skipped NNN and ZZZ alike
    [InlineData("NZN", "9", ScraOutcomes.Unknown)]
    [InlineData("YNN", "2", ScraOutcomes.Error)]    // an error code other than 9 wins
    public void The_outcome_follows_HELMS(string flags, string error, string expected) =>
        Assert.Equal(expected, ScraFiles.ReadReturnLine(ReturnLine("123456789", "X", flags, error))!.Outcome);

    [Fact]
    public void Zero_dates_are_empty_and_EOF_or_blank_lines_are_skipped()
    {
        var r = ScraFiles.ReadReturnLine(ReturnLine("123456789", "X", "NNN", start: "00000000"))!;
        Assert.Null(r.ActiveDutyStartDate);
        Assert.Null(r.ActiveDutyEndDate);
        Assert.Null(ScraFiles.ReadReturnLine("EOF"));
        Assert.Null(ScraFiles.ReadReturnLine("   "));
        Assert.Throws<FormatException>(() => ScraFiles.ReadReturnLine("123456789 too short"));
    }
}
