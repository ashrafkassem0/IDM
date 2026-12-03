using Idm.Domain.Categories;
using Xunit;

namespace Idm.Domain.Tests.Categories;

public class CategoryMatcherTests
{
    [Fact]
    public void SiteMaskWinsOverZipExtension()
    {
        var compressed = Category("Compressed", ["zip"]);
        var site = Category("Site", [], "*.example.com");
        var general = Category("General", []);
        Category[] categories = [compressed, site, general];

        var fromSite = CategoryMatcher.Match(categories, "https://ftp.example.com/bundle.zip");
        var fromExtension = CategoryMatcher.Match(categories, "https://cdn.other.test/bundle.zip");

        Assert.Same(site, fromSite);
        Assert.Same(compressed, fromExtension);
    }

    [Fact]
    public void WildcardMaskMatchesFtpHost()
    {
        var site = Category("Site", [], "*.example.com");
        var general = Category("General", []);

        var match = CategoryMatcher.Match([site, general], "ftp://ftp.example.com/readme.txt");

        Assert.Same(site, match);
    }

    [Fact]
    public void UnknownExtensionReturnsGeneral()
    {
        var general = Category("General", []);
        var compressed = Category("Compressed", ["zip", "rar"]);

        var match = CategoryMatcher.Match(
            [general, compressed],
            "https://example.com/notes.zzz?name=archive.zip");

        Assert.Same(general, match);
    }

    [Fact]
    public void LongerLiteralMaskWins()
    {
        var wild = Category("Wild", [], "*.example.com");
        var exact = Category("Exact", [], "files.example.com");
        var general = Category("General", []);

        var wildFirst = CategoryMatcher.Match(
            [wild, exact, general],
            "https://files.example.com/setup.exe");
        var exactFirst = CategoryMatcher.Match(
            [exact, wild, general],
            "https://files.example.com/setup.exe");

        Assert.Same(exact, wildFirst);
        Assert.Same(exact, exactFirst);
    }

    [Fact]
    public void MaskMatchIgnoresCase()
    {
        var site = Category("Site", [], "*.Example.COM");
        var general = Category("General", []);

        var match = CategoryMatcher.Match([site, general], "ftp://FTP.example.com/data.bin");

        Assert.Same(site, match);
    }

    [Fact]
    public void ExtensionMatchIgnoresQueryStringCaseAndLeadingDot()
    {
        var general = Category("General", []);
        var compressed = Category("Compressed", [".ZIP"]);

        var match = CategoryMatcher.Match(
            [general, compressed],
            "https://cdn.example/Archive.ZiP?name=notes.zzz");

        Assert.Same(compressed, match);
    }

    [Fact]
    public void StarCanMatchAnEmptySpan()
    {
        var site = Category("Site", [], "*example.com");
        var dotted = Category("Dotted", [], "*.example.com");
        var general = Category("General", []);

        var emptyStar = CategoryMatcher.Match([site, general], "https://example.com/index.html");
        var dottedStar = CategoryMatcher.Match([dotted, general], "https://example.com/index.html");

        Assert.Same(site, emptyStar);
        Assert.Same(general, dottedStar);
    }

    [Fact]
    public void WildcardDoesNotMatchADifferentHostSuffix()
    {
        var site = Category("Site", [], "*.example.com");
        var general = Category("General", []);

        var match = CategoryMatcher.Match(
            [site, general],
            "https://ftp.example.com.evil.com/file.txt");

        Assert.Same(general, match);
    }

    [Fact]
    public void EqualLiteralLengthsKeepTheEarlierCategory()
    {
        var first = Category("First", [], "files.*.example.com");
        var second = Category("Second", [], "*.files.example.com");
        var general = Category("General", []);

        var match = CategoryMatcher.Match(
            [first, second, general],
            "https://files.files.example.com/a.bin");

        Assert.Same(first, match);
    }

    [Fact]
    public void MissingGeneralThrows()
    {
        var compressed = Category("Compressed", ["zip"]);

        Assert.Throws<InvalidOperationException>(() =>
            CategoryMatcher.Match([compressed], "https://example.com/notes.zzz"));
    }

    private static Category Category(string name, string[] extensions, string? siteMask = null)
    {
        return new Category(
            Guid.NewGuid(),
            name,
            extensions,
            @"D:\Downloads\" + name,
            rememberLastFolder: false,
            siteMask);
    }
}
