using System.Globalization;

namespace Sls.Domain;

/// <summary>One returned entry: the Type 6 entry detail and its Type 7 return addenda (code 99).</summary>
public sealed record AchReturnItem(string ReturnTraceNumber, string OriginalTraceNumber, string ReasonCode, decimal Amount, string TransactionCode, string AddendaInformation,
    DateOnly? DateOfDeath, string RawRecords);

/// <summary>One Notification of Change: the Type 6 entry detail and its Type 7 addenda (code 98). The payment stands; the bank gives corrected data for future debits.</summary>
public sealed record AchChangeItem(string NoticeTraceNumber, string OriginalTraceNumber, string ChangeCode, string CorrectedData, string RawRecords);

/// <summary>What was read from a bank's return file (docs/02-data-model.md, "ACH files", R-112, R-114).</summary>
public sealed record AchReturnFileContents(IReadOnlyList<string> Problems, string? CompanyId, string? OriginatingDfiId, IReadOnlyList<AchReturnItem> Returns, IReadOnlyList<AchChangeItem> Changes)
{
    public bool IsValid => Problems.Count == 0;
}

/// <summary>
/// Reads the bank's return file: the same envelope as the file we send (types 1, 5, 8 and 9), where each returned entry is a Type 6 followed by a
/// mandatory Type 7. Addenda type code 99 is a return, 98 a notification of change; the original trace number inside it is the key for matching
/// (Reference_Source_code/ACH_Loan_AutoDebit_and_Return_File_Layouts.pdf, sections 3 and 4). A file whose envelope is wrong is refused whole.
/// </summary>
public static class NachaReturnFile
{
    private static readonly string[] CreditCodes = ["21", "22", "23", "24", "31", "32", "33", "34"];
    private static readonly string[] DebitCodes = ["26", "27", "28", "29", "36", "37", "38", "39"];

    public static AchReturnFileContents Parse(string content)
    {
        var problems = new List<string>();
        var lines = content.Split(["\r\n", "\n"], StringSplitOptions.None).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return Refused("The file is empty.");
        if (lines.Count % 10 != 0) problems.Add($"The file has {lines.Count} records; it must be a multiple of 10.");
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Length != NachaFile.RecordLength) problems.Add($"Record {i + 1} is {lines[i].Length} characters; every record must be {NachaFile.RecordLength}.");
        if (problems.Count > 0) return new(problems, null, null, [], []);
        if (lines[0][0] != '1') return Refused("The file doesn't start with a file header.");

        var returns = new List<AchReturnItem>();
        var changes = new List<AchChangeItem>();
        string? companyId = null, odfi = null;
        string? openBatch = null;
        long hash = 0, debit = 0, credit = 0, fileHash = 0, fileDebit = 0, fileCredit = 0;
        var batchRecords = 0;
        var entries = 0;
        var batches = 0;
        var sawFileControl = false;
        for (var i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            switch (line[0])
            {
                case '5':
                    if (openBatch is not null) problems.Add($"Record {i + 1}: a batch starts before the previous one ends.");
                    openBatch = line;
                    (hash, debit, credit, batchRecords) = (0, 0, 0, 0);
                    batches++;
                    companyId ??= line.Substring(40, 10).Trim();
                    odfi ??= line.Substring(79, 8);
                    break;
                case '6':
                {
                    if (openBatch is null) { problems.Add($"Record {i + 1}: an entry outside a batch."); break; }
                    var code = line.Substring(1, 2);
                    var cents = long.Parse(line.Substring(29, 10), CultureInfo.InvariantCulture);
                    hash += long.Parse(line.Substring(3, 8), CultureInfo.InvariantCulture);
                    if (CreditCodes.Contains(code)) credit += cents;
                    else if (DebitCodes.Contains(code)) debit += cents;
                    else problems.Add($"Record {i + 1}: transaction code {code} isn't one a return or notice file carries.");
                    batchRecords++;
                    entries++;
                    // The mandatory addenda follows (the entry's addenda indicator is 1).
                    if (i + 1 >= lines.Count || lines[i + 1][0] != '7') { problems.Add($"Record {i + 1}: a returned entry has no addenda record after it."); break; }
                    var addenda = lines[i + 1];
                    batchRecords++;
                    var type = addenda.Substring(1, 2);
                    var raw = line + "\r\n" + addenda;
                    var trace = line.Substring(79, 15);
                    if (type == "99")
                    {
                        returns.Add(new AchReturnItem(trace, addenda.Substring(6, 15), addenda.Substring(3, 3), cents / 100m, code, addenda.Substring(35, 44).TrimEnd(),
                            ParseDeath(addenda.Substring(21, 6)), raw));
                    }
                    else if (type == "98")
                    {
                        changes.Add(new AchChangeItem(trace, addenda.Substring(6, 15), addenda.Substring(3, 3), addenda.Substring(29, 29).TrimEnd(), raw));
                    }
                    else problems.Add($"Record {i + 2}: addenda type {type} isn't a return (99) or a notification of change (98).");
                    i++; // the addenda was read with its entry
                    break;
                }
                case '8':
                    if (openBatch is null) { problems.Add($"Record {i + 1}: a batch control outside a batch."); break; }
                    if (long.Parse(line.Substring(4, 6), CultureInfo.InvariantCulture) != batchRecords) problems.Add($"Batch {openBatch[87..94]}: the entry/addenda count is wrong.");
                    if (line.Substring(10, 10) != RightMost(hash, 10)) problems.Add($"Batch {openBatch[87..94]}: the entry hash is wrong.");
                    if (long.Parse(line.Substring(20, 12), CultureInfo.InvariantCulture) != debit) problems.Add($"Batch {openBatch[87..94]}: the debit total is wrong.");
                    if (long.Parse(line.Substring(32, 12), CultureInfo.InvariantCulture) != credit) problems.Add($"Batch {openBatch[87..94]}: the credit total is wrong.");
                    fileHash += hash;
                    fileDebit += debit;
                    fileCredit += credit;
                    openBatch = null;
                    break;
                case '9':
                    if (line.Trim('9').Length == 0) break; // padding
                    if (sawFileControl) { problems.Add("There is more than one file control."); break; }
                    sawFileControl = true;
                    if (long.Parse(line.Substring(1, 6), CultureInfo.InvariantCulture) != batches) problems.Add("The file control's batch count is wrong.");
                    if (long.Parse(line.Substring(13, 8), CultureInfo.InvariantCulture) != entries + entries) problems.Add("The file control's entry/addenda count is wrong.");
                    if (line.Substring(21, 10) != RightMost(fileHash, 10)) problems.Add("The file control's entry hash is wrong.");
                    if (long.Parse(line.Substring(31, 12), CultureInfo.InvariantCulture) != fileDebit) problems.Add("The file control's debit total is wrong.");
                    if (long.Parse(line.Substring(43, 12), CultureInfo.InvariantCulture) != fileCredit) problems.Add("The file control's credit total is wrong.");
                    break;
                case '7':
                    problems.Add($"Record {i + 1}: an addenda record with no entry before it.");
                    break;
                default:
                    problems.Add($"Record {i + 1} starts with {line[0]}, which a return file doesn't carry.");
                    break;
            }
        }
        if (openBatch is not null) problems.Add("A batch has no batch control.");
        if (!sawFileControl) problems.Add("The file has no file control.");
        return new(problems, companyId, odfi, returns, changes);
    }

    private static AchReturnFileContents Refused(string problem) => new([problem], null, null, [], []);

    private static string RightMost(long value, int length) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0') is var s && s.Length > length ? s[^length..] : s;

    /// <summary>YYMMDD, or null when blank or zero (only death-related returns carry one).</summary>
    private static DateOnly? ParseDeath(string text) =>
        DateOnly.TryParseExact(text, "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}

/// <summary>One entry of a sample return file: a return (R-code) or a notification of change (C-code) for an entry we sent.</summary>
public sealed record AchSampleReturn(string OriginalTraceNumber, string ReturnTraceNumber, string Code, decimal Amount, string RoutingNumber, string AccountNumber,
    string IdentificationNumber, string ReceiverName, bool IsChange = false, string? CorrectedData = null, string? Information = null);

/// <summary>
/// Writes a return file the way a bank sends one, so the loader can be tested and a demo can show the whole loop (docs/02-data-model.md, "ACH files").
/// Not used to send anything: Pegasus never makes a return file for real.
/// </summary>
public static class NachaReturnFileSample
{
    public static string Build(AchFileHeader header, string companyName, string companyId, string originatingDfiId, DateOnly effective, IReadOnlyList<AchSampleReturn> items)
    {
        var lines = new List<string>
        {
            "1" + "01" + " " + NachaFile.Text(header.ImmediateDestination, 9) + header.ImmediateOrigin.Trim().PadLeft(10) + header.CreatedLocal.ToString("yyMMdd", CultureInfo.InvariantCulture)
                + header.CreatedLocal.ToString("HHmm", CultureInfo.InvariantCulture) + header.FileIdModifier + "094" + "10" + "1"
                + NachaFile.Text(header.ImmediateDestinationName, 23) + NachaFile.Text(header.ImmediateOriginName, 23) + new string(' ', 8),
            "5" + "225" + NachaFile.Text(companyName, 16) + new string(' ', 20) + NachaFile.Text(companyId, 10) + "PPD" + NachaFile.Text("RETURN", 10)
                + effective.ToString("yyMMdd", CultureInfo.InvariantCulture) + effective.ToString("yyMMdd", CultureInfo.InvariantCulture) + "   " + "1" + originatingDfiId + "0000001",
        };
        long hash = 0, debit = 0, credit = 0;
        foreach (var item in items)
        {
            var code = item.IsChange ? "21" : "26"; // return or notification of change for a debit: the amounts are debit-class
            var cents = (long)Math.Round(item.Amount * 100m, 0, MidpointRounding.AwayFromZero);
            lines.Add("6" + code + item.RoutingNumber[..8] + item.RoutingNumber[8] + NachaFile.Text(item.AccountNumber, 17) + cents.ToString(CultureInfo.InvariantCulture).PadLeft(10, '0')
                + NachaFile.Text(item.IdentificationNumber, 15) + NachaFile.Text(item.ReceiverName, 22) + "  " + "1" + item.ReturnTraceNumber);
            hash += long.Parse(item.RoutingNumber[..8], CultureInfo.InvariantCulture);
            if (code == "21") credit += cents; else debit += cents;
            lines.Add(item.IsChange
                ? "7" + "98" + NachaFile.Text(item.Code, 3) + item.OriginalTraceNumber + NachaFile.Text(item.RoutingNumber[..8], 8) + NachaFile.Text(item.CorrectedData, 29) + new string(' ', 21) + item.ReturnTraceNumber
                : "7" + "99" + NachaFile.Text(item.Code, 3) + item.OriginalTraceNumber + "      " + NachaFile.Text(item.RoutingNumber[..8], 8) + NachaFile.Text(item.Information, 44) + item.ReturnTraceNumber);
        }
        var records = items.Count * 2;
        lines.Add("8" + "225" + records.ToString(CultureInfo.InvariantCulture).PadLeft(6, '0') + RightMost(hash, 10) + debit.ToString(CultureInfo.InvariantCulture).PadLeft(12, '0')
            + credit.ToString(CultureInfo.InvariantCulture).PadLeft(12, '0') + NachaFile.Text(companyId, 10) + new string(' ', 19) + new string(' ', 6) + originatingDfiId + "0000001");
        var blocks = (lines.Count + 1 + 9) / 10;
        lines.Add("9" + "000001" + blocks.ToString(CultureInfo.InvariantCulture).PadLeft(6, '0') + records.ToString(CultureInfo.InvariantCulture).PadLeft(8, '0') + RightMost(hash, 10)
            + debit.ToString(CultureInfo.InvariantCulture).PadLeft(12, '0') + credit.ToString(CultureInfo.InvariantCulture).PadLeft(12, '0') + new string(' ', 39));
        while (lines.Count % 10 != 0) lines.Add(new string('9', NachaFile.RecordLength));
        return string.Concat(lines.Select(l => l + NachaFile.Terminator));
    }

    private static string RightMost(long value, int length) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0') is var s && s.Length > length ? s[^length..] : s;
}
