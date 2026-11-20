using Sls.Domain;
using Xunit;

namespace Sls.Domain.Tests;

public class NachaReturnFileTests
{
    private static readonly AchFileHeader Header = new("091000019", "TEXAS SCHOLARSHIP", "1234567890", "TEST BANK", new DateTime(2026, 11, 20, 14, 5, 0), "A");

    private static string Sample(params AchSampleReturn[] items) =>
        NachaReturnFileSample.Build(Header, "TX SCHOLARSHIP", "1234567890", "09100001", new DateOnly(2026, 11, 23), items);

    private static AchSampleReturn Return(string original, string code = "R01", decimal amount = 125.5m) =>
        new(original, "021000020000011", code, amount, "021000021", "123456789", "00000588", "ANN BORROWER", Information: "RETURNED FOR TEST");

    [Fact]
    public void A_return_is_read_with_its_original_trace_number_reason_code_and_amount()
    {
        var file = NachaReturnFile.Parse(Sample(Return("091000010000042", "R01", 125.5m)));
        Assert.True(file.IsValid, string.Join("; ", file.Problems));
        var item = Assert.Single(file.Returns);
        Assert.Equal(("091000010000042", "R01", 125.5m, "021000020000011"), (item.OriginalTraceNumber, item.ReasonCode, item.Amount, item.ReturnTraceNumber));
        Assert.Equal("RETURNED FOR TEST", item.AddendaInformation);
        Assert.Null(item.DateOfDeath);
        Assert.Contains("123456789", item.RawRecords); // the raw records hold the account: they are kept encrypted, never shown
        Assert.Equal(("1234567890", "09100001"), (file.CompanyId, file.OriginatingDfiId));
        Assert.Empty(file.Changes);
    }

    [Fact]
    public void A_notification_of_change_is_read_apart_from_returns()
    {
        var change = new AchSampleReturn("091000010000042", "021000020000012", "C01", 0m, "021000021", "123456789", "00000588", "ANN BORROWER", IsChange: true, CorrectedData: "987654321");
        var file = NachaReturnFile.Parse(Sample(Return("091000010000043", "R02"), change));
        Assert.True(file.IsValid, string.Join("; ", file.Problems));
        Assert.Single(file.Returns);
        var notice = Assert.Single(file.Changes);
        Assert.Equal(("091000010000042", "C01", "987654321"), (notice.OriginalTraceNumber, notice.ChangeCode, notice.CorrectedData));
    }

    [Fact]
    public void A_file_with_a_wrong_hash_count_or_total_a_missing_addenda_or_a_short_record_is_refused()
    {
        var lines = Sample(Return("091000010000042")).Split("\r\n").ToList();

        var badHash = lines.ToList();
        badHash[4] = badHash[4][..10] + "0000000001" + badHash[4][20..]; // the batch control
        Assert.Contains(NachaReturnFile.Parse(string.Join("\r\n", badHash)).Problems, p => p.Contains("entry hash"));

        var badTotal = lines.ToList();
        badTotal[4] = badTotal[4][..20] + "000000000001" + badTotal[4][32..];
        Assert.Contains(NachaReturnFile.Parse(string.Join("\r\n", badTotal)).Problems, p => p.Contains("debit total"));

        var noAddenda = lines.ToList();
        noAddenda.RemoveAt(3); // the type 7 after the entry
        Assert.NotEmpty(NachaReturnFile.Parse(string.Join("\r\n", noAddenda)).Problems);

        var shortRecord = lines.ToList();
        shortRecord[2] = shortRecord[2][..80];
        Assert.Contains(NachaReturnFile.Parse(string.Join("\r\n", shortRecord)).Problems, p => p.Contains("must be 94"));

        Assert.Contains(NachaReturnFile.Parse("").Problems, p => p.Contains("empty"));
        Assert.Contains(NachaReturnFile.Parse(string.Join("\r\n", lines.Take(8))).Problems, p => p.Contains("multiple of 10"));
    }

    [Fact]
    public void The_debit_file_this_system_writes_is_not_a_return_file()
    {
        // An outbound file has entries with no addenda: it must not be loaded as returns.
        var batches = new[] { new AchBatch(new AchBatchHeader("225", "TX SCHOLARSHIP", null, "1234567890", "PPD", "LOAN PYMT", new DateOnly(2026, 11, 23), "09100001", 1),
            [new AchEntryLine("27", "021000021", "123456789", 100m, "00000588", "ANN BORROWER", "", "091000010000042")]) };
        var outbound = NachaFile.Build(Header, batches);
        Assert.False(NachaReturnFile.Parse(outbound).IsValid);
    }
}
