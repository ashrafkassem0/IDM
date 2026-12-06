using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// Pages accepted while exploring one project, including the start page.
/// A script timeout or a thrown script explorer leaves these pages in place.
/// </summary>
public sealed class SiteExploration
{
    internal SiteExploration(
        IReadOnlyList<CrawlLink> pages,
        IReadOnlyList<string> timedOutPages,
        bool stoppedAfterScriptError)
    {
        Pages = pages;
        TimedOutPages = timedOutPages;
        StoppedAfterScriptError = stoppedAfterScriptError;
    }

    /// <summary>Pages accepted before exploration stopped, in acceptance order.</summary>
    public IReadOnlyList<CrawlLink> Pages { get; }

    /// <summary>
    /// Pages whose script look-up timed out.
    /// Each of these addresses is still in <see cref="Pages"/>, without links from that timed-out call.
    /// </summary>
    public IReadOnlyList<string> TimedOutPages { get; }

    /// <summary>
    /// True when the script explorer threw.
    /// Pages accepted before the throw stay in <see cref="Pages"/>.
    /// </summary>
    public bool StoppedAfterScriptError { get; }
}

/// <summary>
/// Walks a project with <see cref="CrawlFrontier"/> and, only when the project asks, <see cref="IScriptExplorer"/>.
/// The caller supplies addresses already present on each page. Nothing is fetched and no file is written.
/// The engine does not reference this type.
/// </summary>
public sealed class SiteExplorer
{
    /// <summary>Time allowed for one page when the caller does not pass a timeout.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly IScriptExplorer _scripts;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// Stores the script explorer and the time allowed for one page.
    /// <paramref name="scripts"/> is not called while the project leaves JavaScript off.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="scripts"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    public SiteExplorer(IScriptExplorer scripts, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        var limit = timeout ?? DefaultTimeout;
        if (limit <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), limit, "The script timeout must be positive.");
        }

        _scripts = scripts;
        _timeout = limit;
    }

    /// <summary>
    /// Accepts pages linked from the start page, then from each accepted page.
    /// <paramref name="linksOnPage"/> supplies addresses already present on that page.
    /// JavaScript exploration runs only when <see cref="GrabberProject.ExploreJavaScript"/> is set.
    /// A timeout adds no links from that call and keeps every page already accepted.
    /// A throw stops the walk and keeps every page already accepted.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> or <paramref name="linksOnPage"/> is null.</exception>
    /// <exception cref="ArgumentException">A page's link list is missing.</exception>
    public SiteExploration Explore(
        GrabberProject project,
        bool doNotClimbFolders,
        bool includeSiblingDomains,
        Func<string, IReadOnlyList<string>> linksOnPage)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(linksOnPage);

        var frontier = new CrawlFrontier(project, doNotClimbFolders, includeSiblingDomains);
        var timedOut = new List<string>();
        while (frontier.TryVisit(out var page))
        {
            var linked = linksOnPage(page.Url);
            if (linked is null)
            {
                throw new ArgumentException("Page links are missing.", nameof(linksOnPage));
            }

            frontier.Offer(page, linked);
            if (!project.ExploreJavaScript)
            {
                continue;
            }

            ScriptExploration exploration;
            try
            {
                exploration = _scripts.Explore(page.Url, _timeout);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                frontier.Stop();
                return Finish(frontier, timedOut, stoppedAfterScriptError: true);
            }

            if (exploration is null)
            {
                throw new InvalidOperationException("The script explorer returned no result.");
            }

            switch (exploration)
            {
                case ScriptExploration.Found found:
                    frontier.Offer(page, found.Addresses);
                    break;
                case ScriptExploration.TimedOut:
                    timedOut.Add(page.Url);
                    break;
                default:
                    throw new InvalidOperationException("The script explorer returned an unknown result.");
            }
        }

        return Finish(frontier, timedOut, stoppedAfterScriptError: false);
    }

    private static SiteExploration Finish(
        CrawlFrontier frontier,
        List<string> timedOut,
        bool stoppedAfterScriptError)
    {
        var pages = frontier.Discovered.Count == 0 ? [] : frontier.Discovered.ToArray();
        IReadOnlyList<string> timeouts = timedOut.Count == 0 ? [] : timedOut.ToArray();
        return new SiteExploration(pages, timeouts, stoppedAfterScriptError);
    }
}
