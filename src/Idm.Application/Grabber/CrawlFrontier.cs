using System.Diagnostics.CodeAnalysis;
using System.Net;
using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>Whether a discovered link is on the start site or somewhere else.</summary>
public enum CrawlSiteKind
{
    /// <summary>
    /// The start host, every grabber scheme on that host, and, when sibling domains are included,
    /// other hosts under the same main domain.
    /// </summary>
    CurrentSite,

    /// <summary>A host the current-site rule does not cover.</summary>
    OtherSite,
}

/// <summary>
/// One link the frontier has accepted. Depth is how many links it sits from the start page.
/// The text never includes a user name or password.
/// </summary>
public sealed class CrawlLink
{
    internal CrawlLink(string url, int depth, CrawlSiteKind kind, int round)
    {
        Url = url;
        Depth = depth;
        Kind = kind;
        Round = round;
    }

    /// <summary>Absolute http, https, or ftp address, without a fragment or user info.</summary>
    public string Url { get; }

    /// <summary>Links from the start page. The start page itself is zero.</summary>
    public int Depth { get; }

    /// <summary>Current site or other site. The kind chooses which depth limit applies.</summary>
    public CrawlSiteKind Kind { get; }

    /// <summary>Round that accepted this link. <see cref="CrawlFrontier.Stop"/> does not change it.</summary>
    public int Round { get; }

    /// <summary>The address only. User info is already removed.</summary>
    public override string ToString() => Url;
}

/// <summary>
/// Decides which links a grabber pass may open.
/// The start page is depth zero on the current site and is always offered.
/// Each later link is one level deeper and is kept only when that depth is within the limit for its kind
/// and <see cref="GrabberFilters"/> allows the page. A page outside the page filter is not offered for fetch.
/// Nothing is fetched and no file is written. File filters and size bounds belong to the result list.
/// </summary>
public sealed class CrawlFrontier
{
    private static readonly IReadOnlyList<CrawlLink> None = [];

    private readonly int _currentSiteDepth;
    private readonly int _otherSitesDepth;
    private readonly bool _doNotClimbFolders;
    private readonly bool _includeSiblingDomains;
    private readonly GrabberFilters _filters;
    private readonly string _startHost;
    private readonly string _mainDomain;
    private readonly string _startDirectory;
    private readonly HashSet<string> _exitPages;
    private readonly Dictionary<string, CrawlLink> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Uri> _bases = new(StringComparer.Ordinal);
    private readonly List<CrawlLink> _discovered = [];
    private readonly Queue<CrawlLink> _pending = new();
    private readonly int _round = 1;

    private bool _isStopped;
    private int? _stoppedRound;

    /// <summary>
    /// Reads depth, the start address, exit pages, and page filters from <paramref name="project"/>.
    /// <paramref name="doNotClimbFolders"/> keeps same-host links under the start page's directory.
    /// <paramref name="includeSiblingDomains"/> treats hosts under the start page's main domain as the current site,
    /// so they use <see cref="GrabberProject.CurrentSiteDepth"/> rather than the other-sites limit.
    /// </summary>
    public CrawlFrontier(GrabberProject project, bool doNotClimbFolders, bool includeSiblingDomains)
    {
        ArgumentNullException.ThrowIfNull(project);
        var start = ParseStart(project.StartPage);
        _currentSiteDepth = project.CurrentSiteDepth;
        _otherSitesDepth = project.OtherSitesDepth;
        _doNotClimbFolders = doNotClimbFolders;
        _includeSiblingDomains = includeSiblingDomains;
        _filters = new GrabberFilters(project);
        _startHost = start.DnsSafeHost;
        _mainDomain = MainDomain(_startHost);
        _startDirectory = DirectoryOf(start);
        _exitPages = ExitPages(project.ExitPages, start);
        Start = Accept(start, depth: 0, CrawlSiteKind.CurrentSite);
    }

    /// <summary>The start page, at depth zero on the current site.</summary>
    public CrawlLink Start { get; }

    /// <summary>The pass these links belong to. The first pass is 1.</summary>
    public int Round => _round;

    /// <summary>True after <see cref="Stop"/>.</summary>
    public bool IsStopped => _isStopped;

    /// <summary>The round <see cref="Stop"/> marked. Null until then.</summary>
    public int? StoppedRound => _stoppedRound;

    /// <summary>
    /// Links accepted so far, including the start page, in acceptance order.
    /// <see cref="Stop"/> leaves this list in place.
    /// </summary>
    public IReadOnlyList<CrawlLink> Discovered => _discovered;

    /// <summary>
    /// Accepts candidates linked from the start page. Each kept link is depth 1.
    /// A candidate that fails the depth, folder, exit-page, or page-filter rules is left out.
    /// </summary>
    public IReadOnlyList<CrawlLink> Offer(IReadOnlyList<string> candidateUrls)
        => Offer(Start, candidateUrls);

    /// <summary>
    /// Accepts candidates linked from <paramref name="from"/>.
    /// Depth is one past that page. The page must already be in this frontier.
    /// After <see cref="Stop"/>, nothing new is accepted.
    /// </summary>
    public IReadOnlyList<CrawlLink> Offer(CrawlLink from, IReadOnlyList<string> candidateUrls)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(candidateUrls);
        if (!_known.ContainsKey(from.Url) || !_bases.TryGetValue(from.Url, out var baseUri))
        {
            throw new ArgumentException("The page is not in this frontier.", nameof(from));
        }

        if (_isStopped || candidateUrls.Count == 0)
        {
            return None;
        }

        var parent = _known[from.Url];
        var depth = parent.Depth + 1;
        var accepted = new List<CrawlLink>();
        foreach (var candidate in candidateUrls)
        {
            if (TryAccept(candidate, baseUri, depth, out var link))
            {
                accepted.Add(link);
            }
        }

        return accepted.Count == 0 ? None : accepted.ToArray();
    }

    /// <summary>
    /// Hands out the next page this round may open, starting with the start page.
    /// Nothing is fetched. After <see cref="Stop"/>, no further page is handed out.
    /// </summary>
    public bool TryVisit([NotNullWhen(true)] out CrawlLink? link)
    {
        if (_isStopped || !_pending.TryDequeue(out var next))
        {
            link = null;
            return false;
        }

        link = next;
        return true;
    }

    /// <summary>
    /// Marks this round stopped and keeps every link already discovered.
    /// Later offers add nothing, and <see cref="TryVisit"/> hands out nothing more.
    /// </summary>
    public void Stop()
    {
        if (_isStopped)
        {
            return;
        }

        _isStopped = true;
        _stoppedRound = _round;
        _pending.Clear();
    }

    private bool TryAccept(string? candidate, Uri baseUri, int depth, [NotNullWhen(true)] out CrawlLink? link)
    {
        link = null;
        if (!TryResolve(candidate, baseUri, out var canonical))
        {
            return false;
        }

        var url = canonical.AbsoluteUri;
        if (_known.ContainsKey(url) || _exitPages.Contains(url) || !_filters.AllowsPage(url))
        {
            return false;
        }

        var kind = IsCurrentHost(canonical.DnsSafeHost) ? CrawlSiteKind.CurrentSite : CrawlSiteKind.OtherSite;
        var limit = kind == CrawlSiteKind.CurrentSite ? _currentSiteDepth : _otherSitesDepth;
        if (depth > limit || !IsWithinStartFolders(canonical))
        {
            return false;
        }

        link = Accept(canonical, depth, kind);
        return true;
    }

    private CrawlLink Accept(Uri canonical, int depth, CrawlSiteKind kind)
    {
        var link = new CrawlLink(canonical.AbsoluteUri, depth, kind, _round);
        _known.Add(link.Url, link);
        _bases.Add(link.Url, canonical);
        _discovered.Add(link);
        _pending.Enqueue(link);
        return link;
    }

    private bool IsCurrentHost(string host)
    {
        if (string.Equals(host, _startHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!_includeSiblingDomains || _mainDomain.Length == 0)
        {
            return false;
        }

        return string.Equals(host, _mainDomain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + _mainDomain, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWithinStartFolders(Uri candidate)
    {
        if (!_doNotClimbFolders
            || !string.Equals(candidate.DnsSafeHost, _startHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var path = candidate.AbsolutePath;
        if (path.StartsWith(_startDirectory, StringComparison.Ordinal))
        {
            return true;
        }

        if (_startDirectory.Length <= 1)
        {
            return false;
        }

        var folder = _startDirectory.TrimEnd('/');
        return string.Equals(path, folder, StringComparison.Ordinal);
    }

    /// <summary>
    /// Main domain of the start host. <c>www.example.com</c> shares <c>example.com</c> with
    /// <c>ftp.example.com</c> and with <c>example.com</c> itself. A leading <c>www.</c> is removed
    /// when the remainder still has a dot. Otherwise one leftmost label is removed when the parent
    /// still has a dot, so the result is never a bare suffix such as <c>com</c>.
    /// </summary>
    private static string MainDomain(string host)
    {
        if (IPAddress.TryParse(host, out _))
        {
            return host;
        }

        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            var remainder = host[4..];
            if (remainder.Contains('.'))
            {
                return remainder;
            }
        }

        var firstDot = host.IndexOf('.');
        var nextDot = firstDot < 0 ? -1 : host.IndexOf('.', firstDot + 1);
        if (firstDot > 0 && nextDot > firstDot)
        {
            return host[(firstDot + 1)..];
        }

        return host;
    }

    private static string DirectoryOf(Uri page)
    {
        var path = page.AbsolutePath;
        if (path.Length == 0 || path == "/")
        {
            return "/";
        }

        if (path.EndsWith('/'))
        {
            return path;
        }

        var slash = path.LastIndexOf('/');
        return slash <= 0 ? "/" : path[..(slash + 1)];
    }

    private static HashSet<string> ExitPages(IReadOnlyList<string> pages, Uri start)
    {
        var exits = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            if (string.IsNullOrWhiteSpace(page))
            {
                continue;
            }

            var text = page.Trim();
            if (!HasScheme(text))
            {
                text = "http://" + text;
            }

            if (TryResolve(text, start, out var canonical))
            {
                exits.Add(canonical.AbsoluteUri);
            }
        }

        return exits;
    }

    private static Uri ParseStart(string startPage)
    {
        var text = startPage.Trim();
        if (!HasScheme(text))
        {
            text = "http://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var absolute)
            || string.IsNullOrEmpty(absolute.DnsSafeHost)
            || !IsGrabberScheme(absolute.Scheme)
            || !TryCanonical(absolute, out var canonical))
        {
            throw new ArgumentException(
                "The start page is not a valid http, https, or ftp address.",
                nameof(startPage));
        }

        return canonical;
    }

    private static bool TryResolve(string? text, Uri baseUri, out Uri canonical)
    {
        if (string.IsNullOrWhiteSpace(text)
            || !Uri.TryCreate(baseUri, text.Trim(), out var absolute)
            || !absolute.IsAbsoluteUri
            || string.IsNullOrEmpty(absolute.DnsSafeHost)
            || !IsGrabberScheme(absolute.Scheme))
        {
            canonical = baseUri;
            return false;
        }

        return TryCanonical(absolute, out canonical);
    }

    /// <summary>
    /// Drops user info and the fragment so a stored address cannot carry a password.
    /// </summary>
    private static bool TryCanonical(Uri absolute, out Uri canonical)
    {
        var flags = UriComponents.Scheme | UriComponents.Host | UriComponents.PathAndQuery;
        if (!absolute.IsDefaultPort)
        {
            flags |= UriComponents.Port;
        }

        var rendered = absolute.GetComponents(flags, UriFormat.UriEscaped);
        if (!Uri.TryCreate(rendered, UriKind.Absolute, out var created))
        {
            canonical = absolute;
            return false;
        }

        canonical = created;
        return true;
    }

    private static bool HasScheme(string value)
    {
        var separator = value.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        for (var index = 0; index < separator; index++)
        {
            var character = value[index];
            if (index == 0)
            {
                if (!char.IsAsciiLetter(character))
                {
                    return false;
                }

                continue;
            }

            if (!char.IsAsciiLetter(character) && character is not ('+' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsGrabberScheme(string scheme)
    {
        return scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase);
    }
}
