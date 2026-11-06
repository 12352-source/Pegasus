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
