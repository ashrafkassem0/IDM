using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Domain.Tests.Grabber;

public class GrabberFiltersTests
{
    [Fact]
    public void ImageStarJpgMatchesImage01AndNotPhoto()
    {
        Assert.True(GrabberFilters.PatternMatches("image*.jpg", "image01.jpg"));
        Assert.True(GrabberFilters.PatternMatches("image*.jpg", "image.jpg"));
        Assert.True(GrabberFilters.PatternMatches("image*.jpg", "Image01.JPG"));
        Assert.False(GrabberFilters.PatternMatches("image*.jpg", "photo.jpg"));
        Assert.False(GrabberFilters.PatternMatches("image*.jpg", "ximage01.jpg"));

        var filters = new GrabberFilters(Project(fileFilters: ["image*.jpg"]));
        var results = filters.ListFiles(
        [
            new GrabberFoundFile("image01.jpg", 10),
            new GrabberFoundFile("photo.jpg", 10),
        ]);

        var kept = Assert.Single(results);
        Assert.Equal("image01.jpg", kept.Name);
    }

    [Fact]
    public void FileUnderTheMinimumSizeDoesNotAppearInTheResults()
    {
        var filters = new GrabberFilters(Project(
            fileFilters: ["image*.jpg"],
            minimumFileBytes: 100,
            maximumFileBytes: 1000));

        var results = filters.ListFiles(
        [
            new GrabberFoundFile("image01.jpg", 99),
            new GrabberFoundFile("image02.jpg", 100),
            new GrabberFoundFile("image03.jpg", 1000),
            new GrabberFoundFile("image04.jpg", 1001),
            new GrabberFoundFile("photo.jpg", 500),
        ]);

        Assert.Equal(["image02.jpg", "image03.jpg"], results.Select(file => file.Name).ToArray());
        Assert.DoesNotContain(results, file => file.SizeBytes < 100);
        Assert.DoesNotContain(results, file => file.Name == "photo.jpg");
    }

    [Fact]
    public void CommaSeparatedMasksMatchEitherFile()
    {
        var filters = new GrabberFilters(Project(fileFilters: ["*.jpg,*.png"]));
        var results = filters.ListFiles(
        [
            new GrabberFoundFile("a.jpg", 1),
            new GrabberFoundFile("b.png", 1),
            new GrabberFoundFile("c.gif", 1),
        ]);

        Assert.Equal(["a.jpg", "b.png"], results.Select(file => file.Name).ToArray());

        var spaced = new GrabberFilters(Project(fileFilters: ["*.jpg *.png"]));
        Assert.Empty(spaced.ListFiles(
        [
            new GrabberFoundFile("a.jpg", 1),
            new GrabberFoundFile("b.png", 1),
        ]));
    }

    [Fact]
    public void ExcludeMaskDropsAFileThatAnIncludeWouldKeep()
    {
        var filters = new GrabberFilters(Project(fileFilters: ["*.jpg,-thumb*.jpg"]));
        var results = filters.ListFiles(
        [
            new GrabberFoundFile("image01.jpg", 8),
            new GrabberFoundFile("thumb01.jpg", 8),
            new GrabberFoundFile("notes.txt", 8),
        ]);

        var kept = Assert.Single(results);
        Assert.Equal("image01.jpg", kept.Name);

        var excludeOnly = new GrabberFilters(Project(fileFilters: ["-*.tmp"]));
        var keptNames = excludeOnly.ListFiles(
        [
            new GrabberFoundFile("a.jpg", 1),
            new GrabberFoundFile("b.tmp", 1),
        ]).Select(file => file.Name);

        Assert.Equal(["a.jpg"], keptNames);
    }

    [Fact]
    public void SameNameAndSameSizeIsHiddenOnce()
    {
        var first = new GrabberFoundFile("Readme.TXT", 20);
        var second = new GrabberFoundFile("readme.txt", 20);
        var otherSize = new GrabberFoundFile("readme.txt", 21);
        var otherName = new GrabberFoundFile("other.txt", 20);

        var byCategory = new GrabberFilters(Project());
        var singleFolder = new GrabberFilters(Project(saveMode: GrabberSaveMode.SingleCategoryFolder));
        Assert.True(byCategory.HidesDuplicates);
        Assert.True(singleFolder.HidesDuplicates);

        var results = byCategory.ListFiles([first, second, otherSize, otherName]);

        Assert.Equal(3, results.Count);
        Assert.Same(first, results[0]);
        Assert.Same(otherSize, results[1]);
        Assert.Same(otherName, results[2]);
        Assert.DoesNotContain(results, file => ReferenceEquals(file, second));
    }

    [Fact]
    public void RelativeFolderSaveKeepsDuplicateNameAndSize()
    {
        var filters = new GrabberFilters(Project(saveMode: GrabberSaveMode.RelativeTree));
        var first = new GrabberFoundFile("readme.txt", 20);
        var second = new GrabberFoundFile("readme.txt", 20);

        Assert.False(filters.HidesDuplicates);

        var results = filters.ListFiles([first, second]);

        Assert.Equal(2, results.Count);
        Assert.Same(first, results[0]);
        Assert.Same(second, results[1]);
    }

    [Fact]
    public void PageOutsideThePageFilterIsNotAllowed()
    {
        var filters = new GrabberFilters(Project(pageFilters: ["*/docs/*,*/help/*", "-*/docs/private/*"]));

        Assert.True(filters.AllowsPage("http://example.com/docs/chapter.html"));
        Assert.True(filters.AllowsPage("http://example.com/help/index.html"));
        Assert.True(filters.AllowsPage("http://ftp.example.com/docs/file.txt"));
        Assert.False(filters.AllowsPage("http://example.com/blog/post.html"));
        Assert.False(filters.AllowsPage("http://example.com/docs/private/hidden.html"));

        var open = new GrabberFilters(Project());
        Assert.True(open.AllowsPage("http://example.com/blog/post.html"));

        var domains = new GrabberFilters(Project(pageFilters: ["*.example.com"]));
        Assert.True(domains.AllowsPage("http://ftp.example.com/a"));
        Assert.False(domains.AllowsPage("http://example.org/a"));
    }

    private static GrabberProject Project(
        IReadOnlyList<string>? pageFilters = null,
        IReadOnlyList<string>? fileFilters = null,
        long? minimumFileBytes = null,
        long? maximumFileBytes = null,
        GrabberSaveMode saveMode = GrabberSaveMode.ByCategory)
        => new(
            Guid.NewGuid(),
            "Site",
            string.Empty,
            "http://example.com/index.html",
            [],
            saveMode,
            convertLinks: false,
            overwriteExisting: false,
            pageFilters ?? [],
            fileFilters ?? [],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            minimumFileBytes: minimumFileBytes,
            maximumFileBytes: maximumFileBytes);
}
