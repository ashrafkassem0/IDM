namespace Idm.Domain.Grabber;

/// <summary>
/// One file the grabber found, before or after the result list is filtered.
/// The name and the size are the identity used to hide duplicates.
/// This value does not open a socket or read from disk.
/// </summary>
public sealed record GrabberFoundFile
{
    /// <summary>
    /// Stores a found file. <paramref name="name"/> is the file name, or a relative path when the site folder is kept.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="name"/> is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> is negative.</exception>
    public GrabberFoundFile(string name, long sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (sizeBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), sizeBytes, "File size cannot be negative.");
        }

        Name = name;
        SizeBytes = sizeBytes;
    }

    /// <summary>File name, or a relative path when the caller kept the site folder.</summary>
    public string Name { get; }

    /// <summary>Size in bytes.</summary>
    public long SizeBytes { get; }
}

/// <summary>
/// Include, exclude, size, and duplicate rules for a grabber project.
/// A star matches any number of characters, including none. Masks inside one filter are separated by commas.
/// A mask that starts with <c>-</c> is an exclude. Every other mask is an include.
/// When no include mask is set, every candidate is included until an exclude mask rejects it.
/// Nothing here contacts a site or writes a file.
/// </summary>
public sealed class GrabberFilters
{
    private readonly string[] _pageIncludes;
    private readonly string[] _pageExcludes;
    private readonly string[] _fileIncludes;
    private readonly string[] _fileExcludes;
    private readonly long? _minimumFileBytes;
    private readonly long? _maximumFileBytes;

    /// <summary>
    /// Reads page filters, file filters, size bounds, and the save mode from <paramref name="project"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public GrabberFilters(GrabberProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        Split(project.PageFilters, out _pageIncludes, out _pageExcludes);
        Split(project.FileFilters, out _fileIncludes, out _fileExcludes);
        _minimumFileBytes = project.MinimumFileBytes;
        _maximumFileBytes = project.MaximumFileBytes;
        HidesDuplicates = project.SaveMode != GrabberSaveMode.RelativeTree;
    }

    /// <summary>
    /// True when a later file with the same name and the same size is left out of the results.
    /// False when the project saves relative folders, because the folder is then part of the file.
    /// </summary>
    public bool HidesDuplicates { get; }

    /// <summary>
    /// True when <paramref name="pattern"/> matches the whole of <paramref name="value"/>.
    /// <c>*</c> matches any run of characters, including an empty run. Matching ignores case.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> or <paramref name="value"/> is null.</exception>
    public static bool PatternMatches(string pattern, string value)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(value);
        if (pattern.Length == 0)
        {
            return false;
        }

        var patternIndex = 0;
        var valueIndex = 0;
        var starIndex = -1;
        var valueAfterStar = 0;

        while (valueIndex < value.Length)
        {
            if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starIndex = patternIndex;
                valueAfterStar = valueIndex;
                patternIndex++;
                continue;
            }

            if (patternIndex < pattern.Length && SameCharacter(pattern, patternIndex, value, valueIndex))
            {
                patternIndex++;
                valueIndex++;
                continue;
            }

            if (starIndex < 0)
            {
                return false;
            }

            valueAfterStar++;
            patternIndex = starIndex + 1;
            valueIndex = valueAfterStar;
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    /// <summary>
    /// True when this page may be fetched.
    /// An empty page-filter list allows every page.
    /// A page that misses every include mask, or hits an exclude mask, is left out.
    /// The mask is compared with the address, its path, its host, and its file name.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pageAddress"/> is null.</exception>
    public bool AllowsPage(string pageAddress)
    {
        ArgumentNullException.ThrowIfNull(pageAddress);
        if (_pageIncludes.Length == 0 && _pageExcludes.Length == 0)
        {
            return true;
        }

        if (_pageIncludes.Length > 0 && !MatchesPage(_pageIncludes, pageAddress))
        {
            return false;
        }

        return !MatchesPage(_pageExcludes, pageAddress);
    }

    /// <summary>
    /// Files that stay in the results, in the same order.
    /// Include masks, exclude masks, and the size bounds are applied first.
    /// The same name with the same size is kept once, unless <see cref="HidesDuplicates"/> is false.
    /// A file under the minimum size, or over the maximum size, is absent.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="found"/> or one of its entries is null.</exception>
    public IReadOnlyList<GrabberFoundFile> ListFiles(IReadOnlyList<GrabberFoundFile> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (found.Count == 0)
        {
            return [];
        }

        var kept = new List<GrabberFoundFile>(found.Count);
        HashSet<NameAndSize>? seen = HidesDuplicates ? new(NameAndSizeComparer.Instance) : null;
        foreach (var file in found)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (!KeepsFile(file))
            {
                continue;
            }

            if (seen is not null && !seen.Add(new NameAndSize(file.Name, file.SizeBytes)))
            {
                continue;
            }

            kept.Add(file);
        }

        return kept.Count == 0 ? [] : kept.ToArray();
    }

    private bool KeepsFile(GrabberFoundFile file)
    {
        if (_minimumFileBytes is long minimum && file.SizeBytes < minimum)
        {
            return false;
        }

        if (_maximumFileBytes is long maximum && file.SizeBytes > maximum)
        {
            return false;
        }

        if (_fileIncludes.Length > 0 && !MatchesName(_fileIncludes, file.Name))
        {
            return false;
        }

        if (MatchesName(_fileExcludes, file.Name))
        {
            return false;
        }

        return true;
    }

    private static bool MatchesPage(string[] masks, string address)
    {
        foreach (var mask in masks)
        {
            if (PageMaskMatches(mask, address))
            {
                return true;
            }
        }

        return false;
    }

    private static bool PageMaskMatches(string mask, string address)
    {
        if (PatternMatches(mask, address))
        {
            return true;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return MatchesFinalSegment(mask, address);
        }

        if (PatternMatches(mask, uri.AbsolutePath)
            || PatternMatches(mask, uri.PathAndQuery)
            || PatternMatches(mask, uri.Host)
            || PatternMatches(mask, uri.Host + uri.AbsolutePath))
        {
            return true;
        }

        var dnsHost = uri.DnsSafeHost;
        if (!string.Equals(dnsHost, uri.Host, StringComparison.OrdinalIgnoreCase)
            && (PatternMatches(mask, dnsHost) || PatternMatches(mask, dnsHost + uri.AbsolutePath)))
        {
            return true;
        }

        return MatchesFinalSegment(mask, uri.AbsolutePath);
    }

    private static bool MatchesName(string[] masks, string name)
    {
        foreach (var mask in masks)
        {
            if (PatternMatches(mask, name) || MatchesFinalSegment(mask, name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesFinalSegment(string mask, string path)
    {
        var segment = FinalSegment(path);
        return segment.Length > 0
            && segment.Length != path.Length
            && PatternMatches(mask, segment);
    }

    private static string FinalSegment(string path)
    {
        var end = path.Length;
        for (var index = 0; index < path.Length; index++)
        {
            if (path[index] is '?' or '#')
            {
                end = index;
                break;
            }
        }

        var start = 0;
        for (var index = 0; index < end; index++)
        {
            if (path[index] is '/' or '\\')
            {
                start = index + 1;
            }
        }

        return start >= end ? string.Empty : path[start..end];
    }

    private static void Split(IReadOnlyList<string> filters, out string[] include, out string[] exclude)
    {
        var includes = new List<string>();
        var excludes = new List<string>();
        foreach (var filter in filters)
        {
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

                if (token[0] == '+' && token.Length > 1)
                {
                    var mask = token[1..].Trim();
                    if (mask.Length > 0)
                    {
                        includes.Add(mask);
                    }

                    continue;
                }

                includes.Add(token);
            }
        }

        include = includes.Count == 0 ? [] : includes.ToArray();
        exclude = excludes.Count == 0 ? [] : excludes.ToArray();
    }

    private static bool SameCharacter(string left, int leftIndex, string right, int rightIndex)
        => string.Compare(
            left,
            leftIndex,
            right,
            rightIndex,
            1,
            StringComparison.OrdinalIgnoreCase) == 0;

    private readonly record struct NameAndSize(string Name, long SizeBytes);

    private sealed class NameAndSizeComparer : IEqualityComparer<NameAndSize>
    {
        public static readonly NameAndSizeComparer Instance = new();

        public bool Equals(NameAndSize x, NameAndSize y)
            => x.SizeBytes == y.SizeBytes
                && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(NameAndSize obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name), obj.SizeBytes);
    }
}
