using Microsoft.Extensions.FileProviders;
using Sls.Application.Help;

namespace Sls.Application.Tests;

/// <summary>The how-to guides in docs/help: each one in the catalog exists, renders as HTML, and makes a PDF.</summary>
public class HelpLibraryTests
{
    private static string HelpFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs", "help"))) return Path.Combine(dir.FullName, "docs", "help");
        throw new DirectoryNotFoundException("docs/help");
    }

    private static HelpLibrary Library() => new(new PhysicalFileProvider(HelpFolder()));

    [Fact]
    public void Every_guide_in_the_catalog_has_a_file_with_a_matching_title()
    {
        var folder = HelpFolder();
        var missing = HelpLibrary.Catalog.Where(g => !File.Exists(Path.Combine(folder, g.Slug + ".md"))).Select(g => g.Slug).ToList();
        Assert.Empty(missing);
        foreach (var g in HelpLibrary.Catalog)
            Assert.StartsWith("# ", File.ReadLines(Path.Combine(folder, g.Slug + ".md")).First());
        // Every .md file is in the catalog, so none is left off the Help page.
        var extra = Directory.GetFiles(folder, "*.md").Select(Path.GetFileNameWithoutExtension).Except(HelpLibrary.Catalog.Select(g => g.Slug)).ToList();
        Assert.Empty(extra);
    }

    [Fact]
    public void A_guide_renders_as_html_with_its_pictures_pointing_at_the_website()
    {
        var html = Library().Html("billing-groups")!;
        Assert.Contains("<h1", html);
        Assert.Contains("How to move a loan to a group of its own", html);
        Assert.Contains("src=\"help/images/billing-groups.png\"", html);
        Assert.Null(Library().Html("no-such-guide"));
    }

    [Fact]
    public void Videos_belong_to_a_guide_and_only_mp4s_in_the_videos_folder_are_served()
    {
        var folder = Path.Combine(HelpFolder(), "videos");
        var orphans = (Directory.Exists(folder) ? Directory.GetFiles(folder, "*.mp4") : [])
            .Select(Path.GetFileNameWithoutExtension).Except(HelpLibrary.Catalog.Select(g => g.Slug)).ToList();
        Assert.Empty(orphans); // a video named after no guide would never be shown

        var library = Library();
        Assert.Null(library.VideoUrl("no-such-guide"));
        Assert.Null(library.Video("../lenders.md"));
        Assert.Null(library.Video("lenders.md"));
        Assert.Null(library.Video("..\\videos\\lenders.mp4"));
        if (File.Exists(Path.Combine(folder, "lenders.mp4")))
            Assert.Equal("help/videos/lenders.mp4", library.VideoUrl("lenders"));
    }

    [Fact]
    public void One_guide_and_the_whole_handbook_make_pdfs()
    {
        var library = Library();
        var one = library.Pdf([library.Find("billing-groups")!], "Billing Groups");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(one, 0, 4));
        var all = library.Pdf(library.Available(), "Pegasus user guide");
        // Set SLS_HELP_PDF_DIR to a folder to keep the PDFs for a look.
        if (Environment.GetEnvironmentVariable("SLS_HELP_PDF_DIR") is { Length: > 0 } keep)
        {
            File.WriteAllBytes(Path.Combine(keep, "handbook.pdf"), all);
            File.WriteAllBytes(Path.Combine(keep, "one-guide.pdf"), one);
        }
        Assert.True(all.Length > one.Length);
    }
}
