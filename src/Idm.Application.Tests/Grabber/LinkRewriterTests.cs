using Idm.Application.Grabber;
using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class LinkRewriterTests
{
    [Fact]
    public void DownloadedLinkBecomesRelativeAndRemoteLinkBecomesAbsolute()
    {
        const string original =
            "<!-- <a href=\"other/missing.png\">keep</a> -->\n"
            + "<script>var x = '<a href=\"missing.png\">';</script>\n"
            + "<a href=\"/images/photo.jpg\">saved</a>\n"
            + "<a href=\"other/missing.png\">remote</a>";
        const string expected =
            "<!-- <a href=\"other/missing.png\">keep</a> -->\n"
            + "<script>var x = '<a href=\"missing.png\">';</script>\n"
            + "<a href=\"../images/photo.jpg\">saved</a>\n"
            + "<a href=\"https://example.com/docs/other/missing.png\">remote</a>";

        InTempDirectory(root =>
        {
            var docs = Path.Combine(root, "docs");
            var images = Path.Combine(root, "images");
            Directory.CreateDirectory(docs);
            Directory.CreateDirectory(images);
            var pagePath = Path.Combine(docs, "index.html");
            var photoPath = Path.Combine(images, "photo.jpg");
            File.WriteAllText(pagePath, original);
            File.WriteAllBytes(photoPath, [1]);

            var template = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);
            new GrabberLinkConversion().RewriteAfterStop(
                template,
                [new SavedHtmlPage(pagePath, "https://example.com/docs/index.html")],
                [new DownloadedResource("https://example.com/images/photo.jpg", photoPath)]);

            Assert.Equal(expected, File.ReadAllText(pagePath));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(photoPath));
        });
    }

    [Fact]
    public void ImagesTemplateDoesNotCallTheRewriter()
    {
        var images = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);
        AssertRewriterNotCalled(images);
    }

    [Fact]
    public void TemplateThatDoesNotSaveHtmlDoesNotCallTheRewriter()
    {
        var pictures = new ProjectTemplate(
            "pictures",
            [],
            ["*.jpg", "*.png"],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            convertLinks: true);
        AssertRewriterNotCalled(pictures);
    }

    [Fact]
    public void FailedReplacementLeavesTheOriginalPageUnchanged()
    {
        const string original = "<a href=\"photo.jpg\">saved</a><a href=\"missing.png\">remote</a>";
        InTempDirectory(root =>
        {
            var pagePath = Path.Combine(root, "index.html");
            var photoPath = Path.Combine(root, "photo.jpg");
            File.WriteAllText(pagePath, original);
            File.WriteAllBytes(photoPath, [1]);
            File.SetAttributes(pagePath, FileAttributes.ReadOnly);

            var template = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);
            var error = Record.Exception(() => new GrabberLinkConversion().RewriteAfterStop(
                template,
                [new SavedHtmlPage(pagePath, "https://example.com/index.html")],
                [new DownloadedResource("https://example.com/photo.jpg", photoPath)]));

            Assert.NotNull(error);
            Assert.Equal(original, File.ReadAllText(pagePath));
            Assert.DoesNotContain(
                Directory.EnumerateFiles(root),
                path => path.EndsWith(".rewrite", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(photoPath));
        });
    }

    private static void AssertRewriterNotCalled(ProjectTemplate template)
    {
        const string original = "<a href=\"photo.jpg\">saved</a><a href=\"missing.png\">remote</a>";
        InTempDirectory(root =>
        {
            var pagePath = Path.Combine(root, "index.html");
            File.WriteAllText(pagePath, original);
            var rewriter = new RecordingRewriter();
            new GrabberLinkConversion(rewriter).RewriteAfterStop(
                template,
                [new SavedHtmlPage(pagePath, "https://example.com/index.html")],
                [new DownloadedResource("https://example.com/photo.jpg", Path.Combine(root, "photo.jpg"))]);

            Assert.Equal(0, rewriter.Calls);
            Assert.Equal(original, File.ReadAllText(pagePath));
        });
    }

    private static void InTempDirectory(Action<string> act)
    {
        var root = Directory.CreateTempSubdirectory("idm-links-");
        try
        {
            act(root.FullName);
        }
        finally
        {
            if (root.Exists)
            {
                foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    file.Attributes = FileAttributes.Normal;
                }

                root.Delete(recursive: true);
            }
        }
    }

    /// <summary>Counts calls. It does not read or write a page.</summary>
    private sealed class RecordingRewriter : ILinkRewriter
    {
        public int Calls { get; private set; }

        public void Rewrite(SavedHtmlPage page, IReadOnlyList<DownloadedResource> downloaded)
        {
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(downloaded);
            Calls++;
        }
    }
}
