using System.Text;
using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// One saved HTML page and the address it was downloaded from.
/// The path is the file on disk. The address is not contacted.
/// </summary>
public sealed class SavedHtmlPage
{
    /// <summary>
    /// Stores a page. <paramref name="path"/> is the saved file.
    /// <paramref name="pageUrl"/> is trimmed and is not contacted.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> or <paramref name="pageUrl"/> is missing.</exception>
    public SavedHtmlPage(string path, string pageUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageUrl);
        Path = path;
        PageUrl = pageUrl.Trim();
    }

    /// <summary>Saved HTML file.</summary>
    public string Path { get; }

    /// <summary>Address the page was downloaded from, with surrounding whitespace removed.</summary>
    public string PageUrl { get; }
}

/// <summary>
/// A file the grabber saved, addressed by the URL it came from.
/// This value does not open the file or the address.
/// </summary>
public sealed class DownloadedResource
{
    /// <summary>
    /// Stores one saved file. <paramref name="url"/> is trimmed and is not contacted.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="url"/> or <paramref name="path"/> is missing.</exception>
    public DownloadedResource(string url, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Url = url.Trim();
        Path = path;
    }

    /// <summary>Address the file was downloaded from, with surrounding whitespace removed.</summary>
    public string Url { get; }

    /// <summary>Saved file.</summary>
    public string Path { get; }
}

/// <summary>
/// Rewrites links in one saved HTML page.
/// A downloaded address becomes a path relative to that page.
/// An address that was not downloaded becomes an absolute http, https, or ftp address.
/// </summary>
public interface ILinkRewriter
{
    /// <summary>
    /// Rewrites links in <paramref name="page"/> using <paramref name="downloaded"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="downloaded"/> is null.</exception>
    /// <exception cref="ArgumentException">A page address or a downloaded address is not absolute http, https, or ftp.</exception>
    void Rewrite(SavedHtmlPage page, IReadOnlyList<DownloadedResource> downloaded);
}

/// <summary>
/// Rewrites links in a saved HTML page, then replaces that page.
/// The new text is written to a copy beside the page. The copy replaces the page only after the copy is complete.
/// A failure while writing the copy or replacing the page leaves the original page unchanged.
/// This type does not contact a site.
/// </summary>
public sealed class LinkRewriter : ILinkRewriter
{
    private static readonly char[] PathSeparators =
    [
        Path.DirectorySeparatorChar,
        Path.AltDirectorySeparatorChar,
    ];

    /// <summary>
    /// Rewrites links in <paramref name="page"/> and replaces the file when the text changes.
    /// A downloaded link becomes a relative path. Any other web link becomes absolute.
    /// User info is left out of the written address.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="downloaded"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="page"/> has no absolute http, https, or ftp address, or a downloaded address is not one.
    /// A downloaded entry is missing.
    /// </exception>
    public void Rewrite(SavedHtmlPage page, IReadOnlyList<DownloadedResource> downloaded)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(downloaded);
        var localByUrl = Index(downloaded);
        var html = File.ReadAllText(page.Path);
        var rewritten = RewriteMarkup(html, CanonicalPage(page), page.Path, localByUrl);
        if (string.Equals(html, rewritten, StringComparison.Ordinal))
        {
            return;
        }

        ReplaceWithCopy(page.Path, rewritten);
    }

    /// <summary>
    /// Writes <paramref name="rewritten"/> beside <paramref name="pagePath"/>, then replaces the page.
    /// The copy is removed when the replacement throws, and the page bytes are left as they were.
    /// </summary>
    private static void ReplaceWithCopy(string pagePath, string rewritten)
    {
        var directory = Path.GetDirectoryName(pagePath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new InvalidOperationException("The saved page has no folder.");
        }

        var copyPath = Path.Combine(
            directory,
            "." + Path.GetFileName(pagePath) + "." + Guid.NewGuid().ToString("N") + ".rewrite");
        try
        {
            File.WriteAllText(copyPath, rewritten);
            File.Replace(copyPath, pagePath, destinationBackupFileName: null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            TryDelete(copyPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The page was not replaced. Losing the copy must not hide that error.
        }
        catch (UnauthorizedAccessException)
        {
            // The page was not replaced. Losing the copy must not hide that error.
        }
    }

    private static Dictionary<string, string> Index(IReadOnlyList<DownloadedResource> downloaded)
    {
        var map = new Dictionary<string, string>(downloaded.Count, StringComparer.Ordinal);
        for (var index = 0; index < downloaded.Count; index++)
        {
            var resource = downloaded[index]
                ?? throw new ArgumentException("A downloaded file is missing.", nameof(downloaded));
            if (!TryWeb(resource.Url, out var absolute))
            {
                throw new ArgumentException(
                    "A downloaded address is not an absolute http, https, or ftp address.",
                    nameof(downloaded));
            }

            map.TryAdd(CanonicalKey(absolute), resource.Path);
        }

        return map;
    }

    private static string RewriteMarkup(
        string html,
        Uri pageUrl,
        string pagePath,
        Dictionary<string, string> localByUrl)
        => new MarkupRewriter(html, pageUrl, pagePath, localByUrl).Rewrite();

    private static Uri CanonicalPage(SavedHtmlPage page)
    {
        if (!TryWeb(page.PageUrl, out var absolute))
        {
            throw new ArgumentException(
                "The page address is not an absolute http, https, or ftp address.",
                nameof(page));
        }

        return absolute;
    }

    /// <summary>
    /// Absolute http, https, or ftp address without user info or a fragment.
    /// False when <paramref name="text"/> is not one of those.
    /// </summary>
    private static bool TryWeb(string text, out Uri canonical)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var absolute)
            || !IsWebScheme(absolute.Scheme)
            || string.IsNullOrEmpty(absolute.Host))
        {
            canonical = new Uri("http://invalid.invalid/");
            return false;
        }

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

    private static string CanonicalKey(Uri absolute)
    {
        var flags = UriComponents.Scheme | UriComponents.Host | UriComponents.PathAndQuery;
        if (!absolute.IsDefaultPort)
        {
            flags |= UriComponents.Port;
        }

        return absolute.GetComponents(flags, UriFormat.UriEscaped);
    }

    private static string AbsoluteForm(Uri absolute)
    {
        var flags = UriComponents.Scheme
            | UriComponents.Host
            | UriComponents.PathAndQuery
            | UriComponents.Fragment;
        if (!absolute.IsDefaultPort)
        {
            flags |= UriComponents.Port;
        }

        return absolute.GetComponents(flags, UriFormat.UriEscaped);
    }

    /// <summary>
    /// Path from the saved page to <paramref name="toFilePath"/>, with <c>/</c> separators.
    /// </summary>
    private static string RelativePath(string fromPagePath, string toFilePath)
    {
        var fromDirectory = Path.GetDirectoryName(Path.GetFullPath(fromPagePath));
        if (string.IsNullOrEmpty(fromDirectory))
        {
            throw new InvalidOperationException("The saved page has no folder.");
        }

        var fromParts = Split(fromDirectory);
        var toParts = Split(Path.GetFullPath(toFilePath));
        if (fromParts.Length == 0
            || toParts.Length == 0
            || !string.Equals(fromParts[0], toParts[0], StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The downloaded file is not on the same drive as the saved page.");
        }

        var common = 0;
        var fileIndex = toParts.Length - 1;
        while (common < fromParts.Length
            && common < fileIndex
            && string.Equals(fromParts[common], toParts[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        var builder = new StringBuilder();
        for (var index = common; index < fromParts.Length; index++)
        {
            builder.Append("../");
        }

        for (var index = common; index < toParts.Length; index++)
        {
            if (builder.Length > 0 && builder[^1] != '/')
            {
                builder.Append('/');
            }

            builder.Append(Uri.EscapeDataString(toParts[index]));
        }

        return builder.Length == 0 ? "." : builder.ToString();
    }

    private static string[] Split(string path)
        => path.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries);

    private static bool IsWebScheme(string scheme)
        => scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True for a scheme that is not http, https, or ftp, such as <c>javascript:</c> or <c>mailto:</c>.
    /// </summary>
    private static bool HasNonWebScheme(string value)
    {
        var separator = value.IndexOf(':');
        if (separator <= 0)
        {
            return false;
        }

        for (var index = 0; index < separator; index++)
        {
            var character = value[index];
            var valid = index == 0
                ? char.IsAsciiLetter(character)
                : char.IsAsciiLetter(character) || character is '+' or '.' or '-';
            if (!valid)
            {
                return false;
            }
        }

        return !IsWebScheme(value[..separator]);
    }

    /// <summary>
    /// Walks tags and rewrites <c>href</c> and <c>src</c>.
    /// A <c>base</c> href is used to resolve later links, then stored as <c>./</c>
    /// so those relative links stay beside the page.
    /// Script and style text, and comments, are copied unchanged.
    /// </summary>
    private sealed class MarkupRewriter
    {
        private readonly string _html;
        private readonly string _pagePath;
        private readonly Dictionary<string, string> _localByUrl;
        private readonly StringBuilder _builder;
        private Uri _baseUri;
        private int _index;
        private bool _sawBase;
        private string _tagName = string.Empty;

        public MarkupRewriter(
            string html,
            Uri pageUrl,
            string pagePath,
            Dictionary<string, string> localByUrl)
        {
            _html = html;
            _pagePath = pagePath;
            _localByUrl = localByUrl;
            _baseUri = pageUrl;
            _builder = new StringBuilder(html.Length);
        }

        public string Rewrite()
        {
            while (_index < _html.Length)
            {
                var start = _index;
                if (_html[_index] != '<')
                {
                    _builder.Append(_html[_index]);
                    _index++;
                    continue;
                }

                if (!TryCopyComment() && !TryCopySpecial())
                {
                    CopyTag();
                }

                if (_index == start)
                {
                    _builder.Append(_html[_index]);
                    _index++;
                }
            }

            return _builder.ToString();
        }

        private bool TryCopyComment()
        {
            if (!StartsWith("<!--"))
            {
                return false;
            }

            var end = _html.IndexOf("-->", _index + 4, StringComparison.Ordinal);
            var stop = end < 0 ? _html.Length : end + 3;
            _builder.Append(_html, _index, stop - _index);
            _index = stop;
            return true;
        }

        private bool TryCopySpecial()
        {
            if (_index + 1 >= _html.Length || _html[_index + 1] is not ('!' or '?'))
            {
                return false;
            }

            CopyThrough('>');
            return true;
        }

        private void CopyTag()
        {
            _builder.Append('<');
            _index++;
            if (_index >= _html.Length)
            {
                return;
            }

            if (_html[_index] == '/')
            {
                CopyThrough('>');
                return;
            }

            var nameStart = _index;
            while (_index < _html.Length && !IsTagNameEnd(_html[_index]))
            {
                _index++;
            }

            _tagName = _html[nameStart.._index];
            _builder.Append(_tagName);
            var selfClosing = CopyAttributes();
            if (!selfClosing && IsRawText(_tagName))
            {
                CopyRawText(_tagName);
            }
        }

        private bool CopyAttributes()
        {
            var selfClosing = false;
            while (_index < _html.Length)
            {
                var character = _html[_index];
                if (character == '>')
                {
                    _builder.Append('>');
                    _index++;
                    return selfClosing;
                }

                if (character == '/')
                {
                    selfClosing = true;
                    _builder.Append('/');
                    _index++;
                    continue;
                }

                if (char.IsWhiteSpace(character))
                {
                    _builder.Append(character);
                    _index++;
                    continue;
                }

                CopyAttribute();
            }

            return selfClosing;
        }

        private void CopyAttribute()
        {
            var nameStart = _index;
            while (_index < _html.Length && !IsAttributeNameEnd(_html[_index]))
            {
                _index++;
            }

            var name = _html[nameStart.._index];
            _builder.Append(name);
            var whitespaceStart = _index;
            while (_index < _html.Length && char.IsWhiteSpace(_html[_index]))
            {
                _index++;
            }

            if (_index >= _html.Length || _html[_index] != '=')
            {
                _builder.Append(_html, whitespaceStart, _index - whitespaceStart);
                return;
            }

            _builder.Append(_html, whitespaceStart, _index - whitespaceStart);
            _builder.Append('=');
            _index++;
            while (_index < _html.Length && char.IsWhiteSpace(_html[_index]))
            {
                _builder.Append(_html[_index]);
                _index++;
            }

            if (_index >= _html.Length)
            {
                return;
            }

            var quote = _html[_index];
            if (quote is '"' or '\'')
            {
                _index++;
                var valueStart = _index;
                while (_index < _html.Length && _html[_index] != quote)
                {
                    _index++;
                }

                var value = _html[valueStart.._index];
                _builder.Append(quote);
                _builder.Append(RewriteAttribute(name, value));
                if (_index < _html.Length)
                {
                    _builder.Append(quote);
                    _index++;
                }

                return;
            }

            var rawStart = _index;
            while (_index < _html.Length
                && !char.IsWhiteSpace(_html[_index])
                && _html[_index] is not ('>' or '/'))
            {
                _index++;
            }

            _builder.Append(RewriteAttribute(name, _html[rawStart.._index]));
        }

        private string RewriteAttribute(string attributeName, string value)
        {
            if (_tagName.Equals("base", StringComparison.OrdinalIgnoreCase)
                && attributeName.Equals("href", StringComparison.OrdinalIgnoreCase))
            {
                if (!_sawBase && TryResolve(value, out var resolved))
                {
                    _baseUri = resolved;
                }

                _sawBase = true;
                return "./";
            }

            if (!IsHrefOrSrc(attributeName))
            {
                return value;
            }

            return RewriteLink(value);
        }

        private string RewriteLink(string value)
        {
            if (!TryResolve(value, out var absolute))
            {
                return value;
            }

            if (_localByUrl.TryGetValue(CanonicalKey(absolute), out var localPath))
            {
                return RelativePath(_pagePath, localPath) + absolute.Fragment;
            }

            return AbsoluteForm(absolute);
        }

        private bool TryResolve(string value, out Uri resolved)
        {
            var trimmed = value.Trim();
            resolved = _baseUri;
            if (trimmed.Length == 0 || trimmed[0] == '#' || HasNonWebScheme(trimmed))
            {
                return false;
            }

            if (!Uri.TryCreate(_baseUri, trimmed, out var absolute)
                || !absolute.IsAbsoluteUri
                || !IsWebScheme(absolute.Scheme)
                || string.IsNullOrEmpty(absolute.Host))
            {
                return false;
            }

            resolved = absolute;
            return true;
        }

        private void CopyRawText(string tagName)
        {
            var end = "</" + tagName;
            while (_index < _html.Length)
            {
                if (StartsWithIgnoreCase(end))
                {
                    var after = _index + end.Length;
                    if (after >= _html.Length || char.IsWhiteSpace(_html[after]) || _html[after] is '>' or '/')
                    {
                        CopyThrough('>');
                        return;
                    }
                }

                _builder.Append(_html[_index]);
                _index++;
            }
        }

        private void CopyThrough(char end)
        {
            while (_index < _html.Length)
            {
                var character = _html[_index];
                _builder.Append(character);
                _index++;
                if (character == end)
                {
                    return;
                }
            }
        }

        private bool StartsWith(string value)
            => _index + value.Length <= _html.Length
                && _html.AsSpan(_index, value.Length).Equals(value, StringComparison.Ordinal);

        private bool StartsWithIgnoreCase(string value)
            => _index + value.Length <= _html.Length
                && _html.AsSpan(_index, value.Length).Equals(value, StringComparison.OrdinalIgnoreCase);

        private static bool IsTagNameEnd(char character)
            => char.IsWhiteSpace(character) || character is '/' or '>';

        private static bool IsAttributeNameEnd(char character)
            => char.IsWhiteSpace(character) || character is '=' or '/' or '>';

        private static bool IsRawText(string tagName)
            => tagName.Equals("script", StringComparison.OrdinalIgnoreCase)
                || tagName.Equals("style", StringComparison.OrdinalIgnoreCase);

        private static bool IsHrefOrSrc(string name)
            => name.Equals("href", StringComparison.OrdinalIgnoreCase)
                || name.Equals("src", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Rewrites saved HTML after the grabber stops or finishes.
/// A template that does not save HTML does not call <see cref="ILinkRewriter"/>.
/// The images template is one of those: it does not save pages, and link conversion stays off.
/// This type does not contact a site and does not schedule the project.
/// </summary>
public sealed class GrabberLinkConversion
{
    private readonly ILinkRewriter _rewriter;

    /// <summary>Uses <see cref="LinkRewriter"/> for pages the template saved as HTML.</summary>
    public GrabberLinkConversion()
        : this(new LinkRewriter())
    {
    }

    /// <summary>
    /// Stores the rewriter. It is not called for a template that does not save HTML.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="rewriter"/> is null.</exception>
    public GrabberLinkConversion(ILinkRewriter rewriter)
    {
        ArgumentNullException.ThrowIfNull(rewriter);
        _rewriter = rewriter;
    }

    /// <summary>
    /// Rewrites <paramref name="pages"/> after a stop or a finished pass.
    /// Images, audio, video, and any other template that does not save HTML return without calling the rewriter.
    /// A template that saves HTML and asked for local links rewrites each <c>.html</c> or <c>.htm</c> page.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="template"/>, <paramref name="pages"/>, or <paramref name="downloaded"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">A saved page is missing.</exception>
    public void RewriteAfterStop(
        ProjectTemplate template,
        IReadOnlyList<SavedHtmlPage> pages,
        IReadOnlyList<DownloadedResource> downloaded)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(downloaded);
        if (!SavesHtml(template))
        {
            return;
        }

        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index] ?? throw new ArgumentException("A saved page is missing.", nameof(pages));
            if (!IsHtmlPath(page.Path))
            {
                continue;
            }

            _rewriter.Rewrite(page, downloaded);
        }
    }

    /// <summary>
    /// True when the template asked to rewrite links and its file filters keep an HTML page.
    /// </summary>
    private static bool SavesHtml(ProjectTemplate template)
        => template.ConvertLinks && KeepsAnHtmlFile(template.FileFilters);

    private static bool IsHtmlPath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".html", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".htm", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <c>index.html</c> or <c>index.htm</c> would be kept.
    /// An empty filter list keeps every file. A list of picture masks does not keep a page.
    /// </summary>
    private static bool KeepsAnHtmlFile(IReadOnlyList<string> fileFilters)
    {
        var includes = new List<string>();
        var excludes = new List<string>();
        foreach (var filter in fileFilters)
        {
            if (string.IsNullOrWhiteSpace(filter))
            {
                continue;
            }

            foreach (var token in filter.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (token is "-" or "+")
                {
                    continue;
                }

                if (token[0] == '-' && token.Length > 1)
                {
                    var mask = token[1..].Trim();
                    if (mask.Length > 0)
                    {
                        excludes.Add(mask);
                    }

                    continue;
                }

                var include = token[0] == '+' && token.Length > 1 ? token[1..].Trim() : token;
                if (include.Length > 0)
                {
                    includes.Add(include);
                }
            }
        }

        return Kept("index.html") || Kept("index.htm");

        bool Kept(string name)
        {
            if (includes.Count > 0 && !Matches(includes, name))
            {
                return false;
            }

            return !Matches(excludes, name);
        }
    }

    private static bool Matches(List<string> masks, string name)
    {
        foreach (var mask in masks)
        {
            if (GrabberFilters.PatternMatches(mask, name))
            {
                return true;
            }
        }

        return false;
    }
}
