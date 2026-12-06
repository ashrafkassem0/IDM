using Idm.Application.Grabber;
using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class ScriptExplorerTests
{
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(2);

    [Fact]
    public void NullScriptExplorerReturnsAnEmptyList()
    {
        var result = new NullScriptExplorer().Explore("http://example.com/index.html", ScriptTimeout);

        var found = Assert.IsType<ScriptExploration.Found>(result);
        Assert.Empty(found.Addresses);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NullScriptExplorer().Explore("http://example.com/index.html", TimeSpan.Zero));
    }

    [Fact]
    public void ExplorationWithTheOptionOffDoesNotCallTheExplorer()
    {
        var scripts = new CountingExplorer(_ => ScriptExploration.ExtraLinks(["http://example.com/from-script.html"]));
        var project = Project(exploreJavaScript: false);
        var exploration = new SiteExplorer(scripts, ScriptTimeout).Explore(
            project,
            doNotClimbFolders: false,
            includeSiblingDomains: false,
            LinksOnPage);

        Assert.Equal(0, scripts.Calls);
        Assert.Null(scripts.SeenTimeout);
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/index.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/page.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/later.html");
        Assert.DoesNotContain(exploration.Pages, link => link.Url == "http://example.com/from-script.html");
        Assert.False(exploration.StoppedAfterScriptError);
    }

    [Fact]
    public void ThrowingExplorerKeepsPagesCollectedBeforeTheFailure()
    {
        var scripts = new CountingExplorer(page =>
        {
            if (page == "http://example.com/index.html")
            {
                return ScriptExploration.ExtraLinks(["http://example.com/from-script.html"]);
            }

            throw new InvalidOperationException("The script host failed.");
        });
        var project = Project(exploreJavaScript: true);
        var exploration = new SiteExplorer(scripts, ScriptTimeout).Explore(
            project,
            doNotClimbFolders: false,
            includeSiblingDomains: false,
            LinksOnPage);

        Assert.Equal(2, scripts.Calls);
        Assert.Equal(ScriptTimeout, scripts.SeenTimeout);
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/index.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/page.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/later.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/from-script.html");
        Assert.DoesNotContain(exploration.Pages, link => link.Url == "http://example.com/only-if-the-second-call-returns.html");
        Assert.True(exploration.StoppedAfterScriptError);
    }

    [Fact]
    public void ScriptTimeoutKeepsCollectedPages()
    {
        var scripts = new CountingExplorer(page =>
        {
            if (page == "http://example.com/index.html")
            {
                return ScriptExploration.Timeout(ScriptTimeout);
            }

            if (page == "http://example.com/page.html")
            {
                return ScriptExploration.ExtraLinks(["http://example.com/from-script.html"]);
            }

            return ScriptExploration.ExtraLinks([]);
        });
        var project = Project(exploreJavaScript: true);
        var exploration = new SiteExplorer(scripts, ScriptTimeout).Explore(
            project,
            doNotClimbFolders: false,
            includeSiblingDomains: false,
            LinksOnPage);

        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/index.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/page.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/later.html");
        Assert.Contains(exploration.Pages, link => link.Url == "http://example.com/from-script.html");
        Assert.Equal(["http://example.com/index.html"], exploration.TimedOutPages);
        var timeout = Assert.IsType<ScriptExploration.TimedOut>(ScriptExploration.Timeout(ScriptTimeout));
        Assert.Equal(ScriptTimeout, timeout.Limit);
        Assert.False(exploration.StoppedAfterScriptError);
        Assert.True(scripts.Calls >= 2);
    }

    private static IReadOnlyList<string> LinksOnPage(string page)
    {
        if (page == "http://example.com/index.html")
        {
            return ["http://example.com/page.html"];
        }

        if (page == "http://example.com/page.html")
        {
            return ["http://example.com/later.html"];
        }

        return [];
    }

    private static GrabberProject Project(bool exploreJavaScript)
        => new(
            Guid.NewGuid(),
            "Site",
            string.Empty,
            "http://example.com/index.html",
            [],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: false,
            [],
            [],
            currentSiteDepth: 2,
            otherSitesDepth: 0,
            exploreJavaScript: exploreJavaScript);

    private sealed class CountingExplorer : IScriptExplorer
    {
        private readonly Func<string, ScriptExploration> _next;

        public CountingExplorer(Func<string, ScriptExploration> next)
        {
            _next = next;
        }

        public int Calls { get; private set; }

        public TimeSpan? SeenTimeout { get; private set; }

        public ScriptExploration Explore(string pageAddress, TimeSpan timeout)
        {
            Calls++;
            SeenTimeout = timeout;
            return _next(pageAddress);
        }
    }
}
