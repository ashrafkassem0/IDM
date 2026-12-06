using Idm.Application.Grabber;
using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class CrawlFrontierTests
{
    [Fact]
    public void OtherSitesDepthZeroDoesNotVisitAPageOutsideTheHost()
    {
        var frontier = new CrawlFrontier(
            Project("http://example.com/docs/index.html", currentSiteDepth: 2, otherSitesDepth: 0),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(
        [
            "http://example.com/docs/next.html",
            "https://example.com/docs/secure.html",
            "ftp://example.com/docs/file.txt",
            "http://other.test/outside.html",
            "https://cdn.example.com/asset",
            "http://example.org/page",
        ]);

        Assert.Equal(3, accepted.Count);
        Assert.All(accepted, link =>
        {
            Assert.Equal(CrawlSiteKind.CurrentSite, link.Kind);
            Assert.Equal(1, link.Depth);
        });

        var visited = VisitAll(frontier);

        Assert.Equal(4, visited.Count);
        Assert.All(visited, link => Assert.Equal("example.com", new Uri(link.Url).DnsSafeHost));
        Assert.Contains(visited, link => link.Depth == 0 && link.Kind == CrawlSiteKind.CurrentSite);
        Assert.DoesNotContain(visited, link => link.Url.Contains("other.test", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(visited, link => link.Url.Contains("cdn.example.com", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(visited, link => link.Url.Contains("example.org", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(frontier.Discovered, link => link.Kind == CrawlSiteKind.OtherSite);
    }

    [Fact]
    public void LinkAboveTheStartPageIsDroppedWhenNoClimbIsOn()
    {
        var frontier = new CrawlFrontier(
            Project("http://example.com/docs/guide/index.html", currentSiteDepth: 2, otherSitesDepth: 1),
            doNotClimbFolders: true,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(
        [
            "http://example.com/docs/guide/chapter.html",
            "http://example.com/docs/guide/sub/page.html",
            "chapter/inside.html",
            "http://example.com/docs/other.html",
            "http://example.com/index.html",
            "../up.html",
            "http://other.test/root",
        ]);

        Assert.Contains(accepted, link => PathOf(link) == "/docs/guide/chapter.html");
        Assert.Contains(accepted, link => PathOf(link) == "/docs/guide/sub/page.html");
        Assert.Contains(accepted, link => PathOf(link) == "/docs/guide/chapter/inside.html");
        Assert.Contains(accepted, link => HostOf(link) == "other.test");
        Assert.DoesNotContain(accepted, link => PathOf(link) == "/docs/other.html");
        Assert.DoesNotContain(accepted, link => PathOf(link) == "/index.html");
        Assert.DoesNotContain(accepted, link => PathOf(link) == "/docs/up.html");
        Assert.DoesNotContain(frontier.Discovered, link => PathOf(link) == "/docs/other.html");
    }

    [Fact]
    public void NoClimbOffKeepsALinkAboveTheStartPage()
    {
        var frontier = new CrawlFrontier(
            Project("http://example.com/docs/guide/index.html", currentSiteDepth: 1, otherSitesDepth: 0),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(["http://example.com/docs/other.html"]);

        Assert.Single(accepted);
        Assert.Equal("/docs/other.html", PathOf(accepted[0]));
        Assert.Equal(CrawlSiteKind.CurrentSite, accepted[0].Kind);
        Assert.Equal(1, accepted[0].Depth);
    }

    [Fact]
    public void SiblingDomainsAreCurrentSiteAtTheCurrentSiteDepth()
    {
        var blockedByCurrentDepth = new CrawlFrontier(
            Project("http://www.example.com/index.html", currentSiteDepth: 0, otherSitesDepth: 4),
            doNotClimbFolders: false,
            includeSiblingDomains: true);

        var limitedToCurrentDepth = blockedByCurrentDepth.Offer(
        [
            "http://ftp.example.com/pub",
            "http://example.com/about",
            "http://www.example.com/deeper",
            "http://other.test/page",
        ]);

        Assert.Single(limitedToCurrentDepth);
        Assert.Equal(CrawlSiteKind.OtherSite, limitedToCurrentDepth[0].Kind);
        Assert.Equal(1, limitedToCurrentDepth[0].Depth);
        Assert.Equal("other.test", HostOf(limitedToCurrentDepth[0]));
        Assert.DoesNotContain(
            VisitAll(blockedByCurrentDepth),
            link => HostOf(link) is "ftp.example.com" or "example.com");

        var widened = new CrawlFrontier(
            Project("http://www.example.com/index.html", currentSiteDepth: 1, otherSitesDepth: 0),
            doNotClimbFolders: false,
            includeSiblingDomains: true);

        var kept = widened.Offer(
        [
            "http://ftp.example.com/pub",
            "https://example.com/about",
            "http://cdn.example.com/a",
            "http://www.example.com/deeper",
            "http://other.test/page",
        ]);

        Assert.Equal(4, kept.Count);
        Assert.All(kept, link =>
        {
            Assert.Equal(CrawlSiteKind.CurrentSite, link.Kind);
            Assert.Equal(1, link.Depth);
        });
        Assert.Contains(kept, link => HostOf(link) == "ftp.example.com");
        Assert.Contains(kept, link => HostOf(link) == "example.com");
        Assert.Contains(kept, link => HostOf(link) == "cdn.example.com");
        Assert.DoesNotContain(kept, link => HostOf(link) == "other.test");
        Assert.DoesNotContain(VisitAll(widened), link => HostOf(link) == "other.test");

        var narrow = new CrawlFrontier(
            Project("http://www.example.com/index.html", currentSiteDepth: 1, otherSitesDepth: 0),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var sameHostOnly = narrow.Offer(
        [
            "http://ftp.example.com/pub",
            "http://example.com/about",
            "http://www.example.com/deeper",
        ]);

        Assert.Single(sameHostOnly);
        Assert.Equal("www.example.com", HostOf(sameHostOnly[0]));
        Assert.Equal(CrawlSiteKind.CurrentSite, sameHostOnly[0].Kind);
    }

    [Fact]
    public void AcceptedLinkCarriesDepthAndKind()
    {
        var frontier = new CrawlFrontier(
            Project("http://example.com/start", currentSiteDepth: 1, otherSitesDepth: 1),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        Assert.Equal(0, frontier.Start.Depth);
        Assert.Equal(CrawlSiteKind.CurrentSite, frontier.Start.Kind);
        Assert.Equal(1, frontier.Start.Round);

        var accepted = frontier.Offer(
        [
            "http://example.com/next",
            "http://other.test/page",
        ]);

        Assert.Equal(CrawlSiteKind.CurrentSite, accepted[0].Kind);
        Assert.Equal(1, accepted[0].Depth);
        Assert.Equal(CrawlSiteKind.OtherSite, accepted[1].Kind);
        Assert.Equal(1, accepted[1].Depth);

        var pastCurrent = frontier.Offer(accepted[0], ["http://example.com/too-deep"]);
        var pastOther = frontier.Offer(accepted[1], ["http://other.test/too-deep"]);

        Assert.Empty(pastCurrent);
        Assert.Empty(pastOther);
        Assert.DoesNotContain(frontier.Discovered, link => link.Url.Contains("too-deep", StringComparison.Ordinal));
    }

    [Fact]
    public void StopMarksTheRoundAndKeepsWhatWasDiscovered()
    {
        var frontier = new CrawlFrontier(
            Project("http://example.com/start", currentSiteDepth: 2, otherSitesDepth: 1),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(
        [
            "http://example.com/a",
            "http://other.test/b",
        ]);

        Assert.Equal(2, accepted.Count);
        Assert.False(frontier.IsStopped);
        Assert.Null(frontier.StoppedRound);
        Assert.Equal(1, frontier.Round);
        var discovered = frontier.Discovered.Select(link => link.Url).ToArray();
        Assert.Equal(3, discovered.Length);

        frontier.Stop();
        frontier.Stop();

        Assert.True(frontier.IsStopped);
        Assert.Equal(frontier.Round, frontier.StoppedRound);
        Assert.Equal(discovered, frontier.Discovered.Select(link => link.Url).ToArray());
        Assert.All(frontier.Discovered, link => Assert.Equal(frontier.StoppedRound, link.Round));
        Assert.Empty(frontier.Offer(["http://example.com/later", "http://other.test/later"]));
        Assert.Equal(discovered, frontier.Discovered.Select(link => link.Url).ToArray());
        Assert.False(frontier.TryVisit(out _));
    }

    [Fact]
    public void ExitPageIsNotVisited()
    {
        var frontier = new CrawlFrontier(
            Project(
                "http://example.com/docs/index.html",
                currentSiteDepth: 2,
                otherSitesDepth: 0,
                exitPages: ["http://example.com/docs/logout"]),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(
        [
            "http://example.com/docs/logout",
            "http://example.com/docs/stay.html",
        ]);

        Assert.Single(accepted);
        Assert.Equal("/docs/stay.html", PathOf(accepted[0]));
        Assert.DoesNotContain(VisitAll(frontier), link => PathOf(link) == "/docs/logout");
    }

    [Fact]
    public void StoredLinkOmitsUserInfo()
    {
        var frontier = new CrawlFrontier(
            Project("http://user:secret@example.com/docs/index.html", currentSiteDepth: 1, otherSitesDepth: 0),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        Assert.DoesNotContain("secret", frontier.Start.Url, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", frontier.Start.ToString(), StringComparison.Ordinal);
        Assert.Equal("example.com", HostOf(frontier.Start));

        var accepted = frontier.Offer(["http://user:secret@example.com/docs/next.html"]);

        Assert.Single(accepted);
        Assert.DoesNotContain("secret", accepted[0].Url, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", accepted[0].ToString(), StringComparison.Ordinal);
        Assert.Equal(CrawlSiteKind.CurrentSite, accepted[0].Kind);
    }

    [Fact]
    public void PageOutsideThePageFilterIsNotOfferedForFetch()
    {
        var frontier = new CrawlFrontier(
            Project(
                "http://example.com/docs/index.html",
                currentSiteDepth: 2,
                otherSitesDepth: 1,
                pageFilters: ["*/docs/*", "-*/docs/private/*"]),
            doNotClimbFolders: false,
            includeSiblingDomains: false);

        var accepted = frontier.Offer(
        [
            "http://example.com/docs/chapter.html",
            "http://example.com/blog/post.html",
            "http://example.com/docs/private/hidden.html",
            "http://other.test/docs/outside.html",
        ]);

        Assert.Equal(2, accepted.Count);
        Assert.Contains(accepted, link => PathOf(link) == "/docs/chapter.html");
        Assert.Contains(accepted, link => PathOf(link) == "/docs/outside.html");
        Assert.DoesNotContain(accepted, link => PathOf(link) == "/blog/post.html");
        Assert.DoesNotContain(accepted, link => PathOf(link) == "/docs/private/hidden.html");

        var visited = VisitAll(frontier);
        Assert.Contains(visited, link => PathOf(link) == "/docs/chapter.html");
        Assert.DoesNotContain(visited, link => PathOf(link) == "/blog/post.html");
        Assert.DoesNotContain(visited, link => PathOf(link) == "/docs/private/hidden.html");
        Assert.DoesNotContain(frontier.Discovered, link => PathOf(link) == "/blog/post.html");
        Assert.DoesNotContain(frontier.Discovered, link => PathOf(link) == "/docs/private/hidden.html");
    }

    private static List<CrawlLink> VisitAll(CrawlFrontier frontier)
    {
        var visited = new List<CrawlLink>();
        while (frontier.TryVisit(out var link))
        {
            visited.Add(link);
        }

        return visited;
    }

    private static string HostOf(CrawlLink link) => new Uri(link.Url).DnsSafeHost;

    private static string PathOf(CrawlLink link) => new Uri(link.Url).AbsolutePath;

    private static GrabberProject Project(
        string startPage,
        int currentSiteDepth,
        int otherSitesDepth,
        IReadOnlyList<string>? exitPages = null,
        IReadOnlyList<string>? pageFilters = null)
        => new(
            Guid.NewGuid(),
            "Site",
            string.Empty,
            startPage,
            exitPages ?? [],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: false,
            pageFilters ?? [],
            [],
            currentSiteDepth,
            otherSitesDepth);
}
