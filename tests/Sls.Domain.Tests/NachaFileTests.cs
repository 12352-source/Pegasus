using Sls.Domain;
using Xunit;

namespace Sls.Domain.Tests;

public class NachaFileTests
{
    private static readonly AchFileHeader Header = new("091000019", "TEST BANK", "1234567890", "SAMPLE LENDER", new DateTime(2026, 11, 20, 14, 5, 0), "A");

    private static AchBatchHeader Batch(int number, string entryClass = "PPD", string service = "225") =>
        new(service, "SAMPLE LENDER", null, "1234567890", entryClass, "LOAN PYMT", new DateOnly(2026, 11, 23), "09100001", number);

    private static AchEntryLine Entry(string code, string routing, decimal amount, string trace, string name = "JEFF BORROWER") =>
        new(code, routing, "123456789", amount, "00000018", name, "  ", trace);

    // 091000019 and 021000021 are well-known test routing numbers with valid check digits.
    private static string Sample(out IReadOnlyList<AchBatch> batches)
    {
        batches =
        [
            new AchBatch(Batch(1), [Entry("27", "091000019", 425.67m, "091000010000042"), Entry("37", "021000021", 50m, "091000010000043")]),
            new AchBatch(Batch(2, "WEB"), [Entry("27", "021000021", 0.5m, "091000010000044")]),
        ];
        return NachaFile.Build(Header, batches);
    }

    [Fact]
    public void Every_record_is_94_characters_and_the_total_is_a_multiple_of_10_with_9_filled_padding()
    {
        var file = Sample(out _);
        var lines = file.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.All(lines, l => Assert.Equal(94, l.Length));
        Assert.Equal(10, lines.Length);
        // header, batch 1 (header, 2 entries, control), batch 2 (header, 1 entry, control), file control = 9; one padding record.
        Assert.StartsWith("101 091000019", lines[0]);
        Assert.Equal(new string('9', 94), lines[^1]);
        Assert.Empty(NachaFile.Check(file));
    }

    [Fact]
    public void An_entry_has_the_amount_in_cents_the_trace_number_and_no_addenda()
    {
        var file = Sample(out _);
        var entry = file.Split("\r\n")[2];
        Assert.Equal('6', entry[0]);
        Assert.Equal("27", entry.Substring(1, 2));
        Assert.Equal("09100001", entry.Substring(3, 8));
        Assert.Equal('9', entry[11]);
        Assert.Equal("0000042567", entry.Substring(29, 10)); // $425.67
        Assert.Equal('0', entry[78]);
        Assert.Equal("091000010000042", entry.Substring(79, 15));
    }

    [Fact]
    public void The_controls_carry_the_counts_the_hash_and_the_debit_totals()
    {
        var file = Sample(out _);
        var lines = file.Split("\r\n");
        var batch1 = lines[4];
        Assert.Equal('8', batch1[0]);
        Assert.Equal("000002", batch1.Substring(4, 6));                  // 2 entries
        Assert.Equal((9100001L + 2100002).ToString().PadLeft(10, '0'), batch1.Substring(10, 10)); // sum of the 8-digit routing IDs
        Assert.Equal("000000047567", batch1.Substring(20, 12));          // $475.67 of debits
        Assert.Equal("000000000000", batch1.Substring(32, 12));
        var control = lines[8];
        Assert.Equal('9', control[0]);
        Assert.Equal("000002", control.Substring(1, 6));                 // 2 batches
        Assert.Equal("000001", control.Substring(7, 6));                 // 1 block of 10
        Assert.Equal("00000003", control.Substring(13, 8));              // 3 entries
        Assert.Equal("000000047617", control.Substring(31, 12));         // $476.17
    }

    [Fact]
    public void A_balanced_batch_totals_its_offsetting_credit_apart_from_the_debits()
    {
        var batches = new[] { new AchBatch(Batch(1, service: "200"), [Entry("27", "091000019", 100m, "091000010000001"), Entry("22", "021000021", 100m, "091000010000002")]) };
        var file = NachaFile.Build(Header, batches);
        Assert.Empty(NachaFile.Check(file));
        var control = file.Split("\r\n")[4];
        Assert.Equal(("000000010000", "000000010000"), (control.Substring(20, 12), control.Substring(32, 12)));
    }

    [Fact]
    public void Text_is_capitalised_cut_to_length_and_anything_else_becomes_a_space()
    {
        Assert.Equal("JEFF O'BRIEN ", NachaFile.Text("Jeff O'Brien", 13));
        Assert.Equal("JOS  GARC", NachaFile.Text("José@Garcia", 9));
        Assert.Equal("ABC", NachaFile.Text("abcdef", 3));
    }

    [Fact]
    public void The_check_finds_a_wrong_hash_a_wrong_total_a_duplicate_trace_a_short_record_and_a_bad_routing_number()
    {
        var file = Sample(out _);
        var lines = file.Split("\r\n").ToList();

        var badHash = lines.ToList();
        badHash[4] = badHash[4][..10] + "0000000001" + badHash[4][20..];
        Assert.Contains(NachaFile.Check(string.Join("\r\n", badHash)), p => p.Contains("entry hash"));

        var badTotal = lines.ToList();
        badTotal[8] = badTotal[8][..31] + "000000000001" + badTotal[8][43..];
        Assert.Contains(NachaFile.Check(string.Join("\r\n", badTotal)), p => p.Contains("debit total"));

        var duplicate = lines.ToList();
        duplicate[3] = duplicate[3][..79] + "091000010000042";
        Assert.Contains(NachaFile.Check(string.Join("\r\n", duplicate)), p => p.Contains("used twice"));

        var shortRecord = lines.ToList();
        shortRecord[2] = shortRecord[2][..90];
        Assert.Contains(NachaFile.Check(string.Join("\r\n", shortRecord)), p => p.Contains("must be 94"));

        var badRouting = lines.ToList();
        badRouting[2] = badRouting[2][..11] + "1" + badRouting[2][12..];
        Assert.Contains(NachaFile.Check(string.Join("\r\n", badRouting)), p => p.Contains("routing number"));

        Assert.Contains(NachaFile.Check(string.Join("\r\n", lines.Take(8))), p => p.Contains("multiple of 10"));
    }
}

public class BankingDaysTests
{
    [Theory]
    [InlineData(2026, 11, 20, true)]   // an ordinary Friday
    [InlineData(2026, 11, 21, false)]  // Saturday
    [InlineData(2026, 11, 26, false)]  // Thanksgiving
    [InlineData(2026, 11, 11, false)]  // Veterans Day (a Wednesday)
    [InlineData(2026, 12, 25, false)]  // Christmas (a Friday)
    [InlineData(2026, 9, 7, false)]    // Labor Day
    [InlineData(2026, 7, 3, true)]     // July 4 is a Saturday in 2026: not observed, the Friday before is open
    [InlineData(2027, 7, 5, false)]    // July 4 is a Sunday in 2027: observed on the Monday
    [InlineData(2026, 6, 19, false)]   // Juneteenth (a Friday)
    [InlineData(2026, 5, 25, false)]   // Memorial Day
    [InlineData(2026, 1, 19, false)]   // Martin Luther King Jr. Day
    [InlineData(2026, 10, 12, false)]  // Columbus Day
    public void A_banking_day_is_not_a_weekend_or_a_Federal_Reserve_holiday(int year, int month, int day, bool expected) =>
        Assert.Equal(expected, BankingDays.IsBankingDay(new DateOnly(year, month, day)));

    [Fact]
    public void Banking_days_are_counted_past_weekends_and_holidays()
    {
        Assert.Equal(new DateOnly(2026, 11, 2), BankingDays.Add(new DateOnly(2026, 10, 28), 3));  // Wed -> Thu, Fri, Mon
        Assert.Equal(new DateOnly(2026, 11, 30), BankingDays.Add(new DateOnly(2026, 11, 24), 3)); // Tue -> Wed, Fri (Thanksgiving is Thu), Mon
        Assert.Equal(new DateOnly(2026, 10, 28), BankingDays.Add(new DateOnly(2026, 10, 28), 0));
    }

    [Fact]
    public void Banking_days_between_two_dates_skip_weekends_and_holidays()
    {
        Assert.Equal(1, BankingDays.Between(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 23)));  // Fri -> Mon
        Assert.Equal(3, BankingDays.Between(new DateOnly(2026, 11, 24), new DateOnly(2026, 11, 30)));  // Tue -> Wed, Fri (Thanksgiving Thu), Mon
        Assert.Equal(0, BankingDays.Between(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 23)));
        Assert.Equal(0, BankingDays.Between(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public void A_prenote_is_a_zero_amount_debit_style_entry_that_checks_clean()
    {
        var header = new AchBatchHeader("200", "CO", null, "1234567890", "PPD", "LOAN PYMT", new DateOnly(2026, 10, 30), "09100001", 1);
        var batch = new AchBatch(header, [new AchEntryLine(AchTransactionCodes.PrenoteFor(BankAccountTypes.Checking), "021000021", "123456789", 0m, "L1", "ANN", "", "091000010000001")]);
        var text = NachaFile.Build(new AchFileHeader("091000019", "BANK", "1234567890", "CO", new DateTime(2026, 10, 29, 9, 0, 0), "A"), [batch]);
        Assert.Empty(NachaFile.Check(text));
        Assert.Equal(("28", "0000000000"), (text.Split("\r\n").Single(l => l.StartsWith('6')).Substring(1, 2), text.Split("\r\n").Single(l => l.StartsWith('6')).Substring(29, 10)));
        Assert.Equal((1, 0m), NachaFile.Totals([batch]));
        Assert.True(AchTransactionCodes.IsPrenote("38"));
    }

    [Fact]
    public void The_nearest_banking_day_is_found_before_after_and_next()
    {
        Assert.Equal(new DateOnly(2026, 11, 25), BankingDays.OnOrBefore(new DateOnly(2026, 11, 26))); // before Thanksgiving
        Assert.Equal(new DateOnly(2026, 11, 27), BankingDays.OnOrAfter(new DateOnly(2026, 11, 26)));
        Assert.Equal(new DateOnly(2026, 11, 23), BankingDays.NextAfter(new DateOnly(2026, 11, 20))); // Friday -> Monday
        Assert.Equal(new DateOnly(2026, 11, 20), BankingDays.OnOrBefore(new DateOnly(2026, 11, 22)));
    }
}
