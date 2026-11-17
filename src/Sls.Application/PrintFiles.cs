namespace Sls.Application;

/// <summary>Builds the path of a PDF written to a print folder (bills, repayment disclosures).</summary>
public static class PrintFiles
{
    /// <summary>
    /// The file's full path inside <paramref name="folder"/>. Throws an IOException (so the document is held with
    /// the reason) if the name would land anywhere else, e.g. a lender code holding "..\" (security check, 2026-11-06).
    /// </summary>
    public static string PathIn(string folder, string fileName)
    {
        var root = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine(root, fileName));
        var inside = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (Path.GetFileName(fileName) != fileName || !path.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            throw new IOException("the file name isn't safe (check the lender code).");
        return path;
    }
}

/// <summary>
/// Where finished bills and disclosures are written for staff to print (Q-48). The PDF is always kept in the database
/// too; this is the print copy. The location is the setting <c>Billing:PrintFolder</c> or <c>Letters:PrintFolder</c>.
/// A container's own disk isn't kept, so on AWS a second implementation (an S3 location) replaces the folder one
/// (docs/10-portability-plan.md, B). A failure must be an <see cref="IOException"/>, which holds the document with the reason.
/// </summary>
public interface IPrintFileStore
{
    Task WriteAsync(string location, string fileName, byte[] content, CancellationToken ct);
}

/// <summary>A folder on a disk or network share: the only store until the AWS area exists.</summary>
public sealed class FolderPrintFileStore : IPrintFileStore
{
    public async Task WriteAsync(string location, string fileName, byte[] content, CancellationToken ct)
    {
        var path = PrintFiles.PathIn(location, fileName); // refuses a name that would land outside the folder
        Directory.CreateDirectory(location);
        await File.WriteAllBytesAsync(path, content, ct);
    }
}
