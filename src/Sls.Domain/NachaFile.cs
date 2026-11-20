using System.Globalization;

namespace Sls.Domain;

/// <summary>The file header values that come from the lender and the run (docs/02-data-model.md, "Lender: NACHA fields").</summary>
public sealed record AchFileHeader(string ImmediateDestination, string ImmediateDestinationName, string ImmediateOrigin, string ImmediateOriginName,
    DateTime CreatedLocal, string FileIdModifier);

/// <summary>A batch header: one entry class, one company, one effective date.</summary>
public sealed record AchBatchHeader(string ServiceClassCode, string CompanyName, string? CompanyDiscretionaryData, string CompanyId, string EntryClass,
    string EntryDescription, DateOnly EffectiveEntryDate, string OriginatingDfiId, int BatchNumber);

/// <summary>One Type 6 entry detail. The routing number is the receiving bank's 9 digits, and the account number as the bank knows it.</summary>
public sealed record AchEntryLine(string TransactionCode, string RoutingNumber, string AccountNumber, decimal Amount, string IdentificationNumber,
    string ReceiverName, string DiscretionaryData, string TraceNumber);

public sealed record AchBatch(AchBatchHeader Header, IReadOnlyList<AchEntryLine> Entries);

/// <summary>
/// Writes and checks a Nacha ACH file: fixed-width records of exactly 94 characters (docs/02-data-model.md, "ACH files", R-109 – R-111;
/// Reference_Source_code/ACH_Loan_AutoDebit_and_Return_File_Layouts.pdf). No addenda: a debit-only loan file needs none.
/// </summary>
public static class NachaFile
{
    public const int RecordLength = 94;
    public const string Terminator = "\r\n";

    // ---- text helpers ----

    /// <summary>Upper case, only the characters Nacha text may hold (anything else becomes a space), cut to <paramref name="length"/>.</summary>
    public static string Text(string? value, int length)
    {
        var text = new string((value ?? "").ToUpperInvariant().Select(c => NachaRules.IsNachaText(c.ToString()) ? c : ' ').ToArray());
        return text.Length > length ? text[..length] : text.PadRight(length);
    }

    private static string Num(long value, int length) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0') is var s && s.Length == length ? s : throw new ArgumentException($"{value} doesn't fit in {length} digits.");

    private static long Cents(decimal amount) => (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

    private static string RightMost(long value, int length) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0') is var s && s.Length > length ? s[^length..] : s;

    // ---- building ----

    /// <summary>The whole file: header, each batch, the file control, and 9-filled records to a multiple of 10. Records end with CR LF.</summary>
    public static string Build(AchFileHeader file, IReadOnlyList<AchBatch> batches)
    {
        var lines = new List<string>
        {
            "1" + "01" + " " + Text(file.ImmediateDestination, 9) + file.ImmediateOrigin.Trim().PadLeft(10) + file.CreatedLocal.ToString("yyMMdd", CultureInfo.InvariantCulture)
                + file.CreatedLocal.ToString("HHmm", CultureInfo.InvariantCulture) + file.FileIdModifier + "094" + "10" + "1"
                + Text(file.ImmediateDestinationName, 23) + Text(file.ImmediateOriginName, 23) + new string(' ', 8),
        };

        long fileHash = 0, fileDebit = 0, fileCredit = 0;
        var entryCount = 0;
        foreach (var batch in batches)
        {
            var h = batch.Header;
            lines.Add("5" + h.ServiceClassCode + Text(h.CompanyName, 16) + Text(h.CompanyDiscretionaryData, 20) + Text(h.CompanyId, 10) + h.EntryClass
                + Text(h.EntryDescription, 10) + h.EffectiveEntryDate.ToString("yyMMdd", CultureInfo.InvariantCulture).PadRight(6)
                + h.EffectiveEntryDate.ToString("yyMMdd", CultureInfo.InvariantCulture) + "   " + "1" + h.OriginatingDfiId + Num(h.BatchNumber, 7));

            long hash = 0, debit = 0, credit = 0;
            foreach (var e in batch.Entries)
            {
                lines.Add("6" + e.TransactionCode + e.RoutingNumber[..8] + e.RoutingNumber[8] + Text(e.AccountNumber, 17) + Num(Cents(e.Amount), 10)
                    + Text(e.IdentificationNumber, 15) + Text(e.ReceiverName, 22) + Text(e.DiscretionaryData, 2) + "0" + e.TraceNumber);
                hash += long.Parse(e.RoutingNumber[..8], CultureInfo.InvariantCulture);
                if (AchTransactionCodes.IsDebit(e.TransactionCode)) debit += Cents(e.Amount);
                else credit += Cents(e.Amount);
            }
            // In the batch header above, positions 64-69 are the company descriptive date (shown as the effective date) and 70-75 the effective entry date.
            lines.Add("8" + h.ServiceClassCode + Num(batch.Entries.Count, 6) + RightMost(hash, 10) + Num(debit, 12) + Num(credit, 12) + Text(h.CompanyId, 10)
                + new string(' ', 19) + new string(' ', 6) + h.OriginatingDfiId + Num(h.BatchNumber, 7));
            fileHash += hash;
            fileDebit += debit;
            fileCredit += credit;
            entryCount += batch.Entries.Count;
        }

        // The file control counts every physical record including itself and the padding, in blocks of 10.
        var recordsBeforePadding = lines.Count + 1;
        var blocks = (recordsBeforePadding + 9) / 10;
        lines.Add("9" + Num(batches.Count, 6) + Num(blocks, 6) + Num(entryCount, 8) + RightMost(fileHash, 10) + Num(fileDebit, 12) + Num(fileCredit, 12) + new string(' ', 39));
        while (lines.Count % 10 != 0) lines.Add(new string('9', RecordLength));
        return string.Concat(lines.Select(l => l + Terminator));
    }

    // ---- checking ----

    /// <summary>
    /// Reads a file back and lists what's wrong (docs/02-data-model.md, "ACH files", R-111): every record 94 characters, the batch and file
    /// controls recompute, trace numbers are unique, the total is a multiple of 10. An empty list means it can be written.
    /// </summary>
    public static List<string> Check(string content)
    {
        var problems = new List<string>();
        var lines = content.Split(["\r\n", "\n"], StringSplitOptions.None).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return ["The file is empty."];
        if (lines.Count % 10 != 0) problems.Add($"The file has {lines.Count} records; it must be a multiple of 10.");
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Length != RecordLength) problems.Add($"Record {i + 1} is {lines[i].Length} characters; every record must be {RecordLength}.");
        if (problems.Count > 0) return problems;

        if (lines[0][0] != '1') problems.Add("The file doesn't start with a file header.");
        var traces = new HashSet<string>(StringComparer.Ordinal);
        long fileHash = 0, fileDebit = 0, fileCredit = 0;
        var batches = 0;
        var entries = 0;
        string? openBatch = null;
        long hash = 0, debit = 0, credit = 0;
        var count = 0;
        var done = false;
        for (var i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            switch (line[0])
            {
                case '5':
                    if (openBatch is not null) problems.Add($"Batch {line[87..94]} starts before the previous batch ends.");
                    (openBatch, hash, debit, credit, count) = (line, 0, 0, 0, 0);
                    batches++;
                    break;
                case '6':
                    if (openBatch is null) { problems.Add($"Record {i + 1} is an entry outside a batch."); break; }
                    var routing = line.Substring(3, 8) + line[11];
                    if (!BankNumbers.IsValidRoutingNumber(routing)) problems.Add($"Record {i + 1}: the routing number isn't valid.");
                    var code = line.Substring(1, 2);
                    var cents = long.Parse(line.Substring(29, 10), CultureInfo.InvariantCulture);
                    if (!AchTransactionCodes.IsDebit(code) && !AchTransactionCodes.IsCredit(code)) problems.Add($"Record {i + 1}: transaction code {code} isn't one this system writes.");
                    hash += long.Parse(line.Substring(3, 8), CultureInfo.InvariantCulture);
                    if (AchTransactionCodes.IsDebit(code)) debit += cents; else credit += cents;
                    count++;
                    entries++;
                    var trace = line.Substring(79, 15);
                    if (!traces.Add(trace)) problems.Add($"Record {i + 1}: trace number {trace} is used twice.");
                    break;
                case '8':
                    if (openBatch is null) { problems.Add($"Record {i + 1} is a batch control outside a batch."); break; }
                    if (line.Substring(1, 3) != openBatch.Substring(1, 3)) problems.Add($"Batch {openBatch[87..94]}: the service class differs between its header and control.");
                    if (line.Substring(44, 10) != openBatch.Substring(40, 10)) problems.Add($"Batch {openBatch[87..94]}: the company ID differs between its header and control.");
                    if (line.Substring(79, 8) != openBatch.Substring(79, 8)) problems.Add($"Batch {openBatch[87..94]}: the originating DFI ID differs between its header and control.");
                    if (line.Substring(87, 7) != openBatch.Substring(87, 7)) problems.Add($"Batch {openBatch[87..94]}: the batch number differs between its header and control.");
                    if (long.Parse(line.Substring(4, 6), CultureInfo.InvariantCulture) != count) problems.Add($"Batch {openBatch[87..94]}: the entry count is wrong.");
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
                    if (done) { problems.Add("There is more than one file control."); break; }
                    done = true;
                    if (long.Parse(line.Substring(1, 6), CultureInfo.InvariantCulture) != batches) problems.Add("The file control's batch count is wrong.");
                    if (long.Parse(line.Substring(7, 6), CultureInfo.InvariantCulture) != lines.Count / 10) problems.Add("The file control's block count is wrong.");
                    if (long.Parse(line.Substring(13, 8), CultureInfo.InvariantCulture) != entries) problems.Add("The file control's entry count is wrong.");
                    if (line.Substring(21, 10) != RightMost(fileHash, 10)) problems.Add("The file control's entry hash is wrong.");
                    if (long.Parse(line.Substring(31, 12), CultureInfo.InvariantCulture) != fileDebit) problems.Add("The file control's debit total is wrong.");
                    if (long.Parse(line.Substring(43, 12), CultureInfo.InvariantCulture) != fileCredit) problems.Add("The file control's credit total is wrong.");
                    break;
                default:
                    problems.Add($"Record {i + 1} starts with {line[0]}, which this system doesn't write.");
                    break;
            }
        }
        if (openBatch is not null) problems.Add("A batch has no batch control.");
        if (!done) problems.Add("The file has no file control.");
        return problems;
    }

    /// <summary>Totals of a file written by <see cref="Build"/>, for the AchFile row.</summary>
    public static (int Entries, decimal TotalDebit) Totals(IReadOnlyList<AchBatch> batches) =>
        (batches.Sum(b => b.Entries.Count), batches.Sum(b => b.Entries.Where(e => AchTransactionCodes.IsDebit(e.TransactionCode)).Sum(e => e.Amount)));
}
