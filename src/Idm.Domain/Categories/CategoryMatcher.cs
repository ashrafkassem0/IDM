namespace Idm.Domain.Categories;

/// <summary>
/// Chooses one category for a download address.
/// A site mask that matches the host wins over a file extension.
/// When nothing matches, the category named General is used.
/// The address is read as text and is not contacted.
/// </summary>
public static class CategoryMatcher
{
    /// <summary>
    /// Returns the category for <paramref name="address"/>.
    /// </summary>
    /// <param name="categories">Categories to choose from. One of them must be named General.</param>
    /// <param name="address">URL or address. Site masks are compared with the host. The query string is ignored.</param>
    /// <returns>The matching category, or the category named General.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="categories"/> or <paramref name="address"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No category is named General.</exception>
    public static Category Match(IReadOnlyList<Category> categories, string address)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(address);

        var (host, path) = ReadAddress(address);
        if (host is not null)
        {
            var site = MatchSite(categories, host);
            if (site is not null)
            {
                return site;
            }
        }

        var extension = ExtensionOf(path);
        if (extension is not null)
        {
            var byExtension = MatchExtension(categories, extension);
            if (byExtension is not null)
            {
                return byExtension;
            }
        }

        return FindGeneral(categories);
    }

    /// <summary>
    /// Picks the matching site mask with the most characters other than <c>*</c>.
    /// An equal count keeps the earlier category.
    /// </summary>
    private static Category? MatchSite(IReadOnlyList<Category> categories, string host)
    {
        Category? best = null;
        var bestLiterals = -1;

        foreach (var category in categories)
        {
            var mask = category.SiteMask;
            if (mask is null || !MaskMatches(mask, host))
            {
                continue;
            }

            var literals = LiteralLength(mask);
            if (literals > bestLiterals)
            {
                best = category;
                bestLiterals = literals;
            }
        }

        return best;
    }

    private static Category? MatchExtension(IReadOnlyList<Category> categories, string extension)
    {
        foreach (var category in categories)
        {
            if (ListsExtension(category, extension))
            {
                return category;
            }
        }

        return null;
    }

    private static bool ListsExtension(Category category, string extension)
    {
        foreach (var listed in category.Extensions)
        {
            if (SameExtension(listed, extension))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameExtension(string listed, string extension)
    {
        var listedCore = WithoutLeadingDot(listed);
        var extensionCore = WithoutLeadingDot(extension);
        return listedCore.Length > 0
            && listedCore.Equals(extensionCore, StringComparison.OrdinalIgnoreCase);
    }

    private static string WithoutLeadingDot(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length > 0 && trimmed[0] == '.')
        {
            return trimmed[1..];
        }

        return trimmed;
    }

    private static Category FindGeneral(IReadOnlyList<Category> categories)
    {
        foreach (var category in categories)
        {
            if (category.Name.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                return category;
            }
        }

        throw new InvalidOperationException("No category named General is available.");
    }

    private static (string? Host, string Path) ReadAddress(string address)
    {
        var text = address.Trim();
        if (text.Length == 0)
        {
            return (null, "");
        }

        var body = text;
        var explicitAuthority = false;
        var schemeMark = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeMark >= 0)
        {
            body = text[(schemeMark + 3)..];
            explicitAuthority = true;
        }
        else if (text.StartsWith("//", StringComparison.Ordinal))
        {
            body = text[2..];
            explicitAuthority = true;
        }

        var authorityLength = IndexOfAuthorityEnd(body);
        var authority = body[..authorityLength];
        var path = body[authorityLength..];

        if (explicitAuthority)
        {
            return (HostOf(authority), path);
        }

        if (authorityLength < body.Length && body[authorityLength] == '/' && LooksLikeAuthority(authority))
        {
            return (HostOf(authority), path);
        }

        if (authorityLength == body.Length && LooksLikeAuthority(authority))
        {
            return (HostOf(authority), body);
        }

        return (null, body);
    }

    private static int IndexOfAuthorityEnd(string body)
    {
        for (var index = 0; index < body.Length; index++)
        {
            if (body[index] is '/' or '?' or '#')
            {
                return index;
            }
        }

        return body.Length;
    }

    private static string? HostOf(string authority)
    {
        if (authority.Length == 0)
        {
            return null;
        }

        var host = authority;
        var at = host.LastIndexOf('@');
        if (at >= 0)
        {
            host = host[(at + 1)..];
        }

        if (host.Length == 0)
        {
            return null;
        }

        if (host[0] == '[')
        {
            var close = host.IndexOf(']');
            return close > 1 ? host[1..close] : null;
        }

        var colon = host.LastIndexOf(':');
        if (colon > 0 && IsPort(host[(colon + 1)..]))
        {
            host = host[..colon];
        }

        return host.Length == 0 ? null : host;
    }

    private static bool IsPort(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool LooksLikeAuthority(string authority)
    {
        if (authority.Length == 0)
        {
            return false;
        }

        foreach (var character in authority)
        {
            if (char.IsWhiteSpace(character))
            {
                return false;
            }
        }

        if (authority.Contains('.') || authority[0] == '[')
        {
            return true;
        }

        return authority.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The file name is the last path segment. <c>?</c> and <c>#</c> end the path.
    /// A name with no dot, or a trailing dot, has no extension.
    /// </summary>
    private static string? ExtensionOf(string path)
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

        var dot = -1;
        for (var index = start; index < end; index++)
        {
            if (path[index] == '.')
            {
                dot = index;
            }
        }

        if (dot <= start || dot == end - 1)
        {
            return null;
        }

        return path[(dot + 1)..end];
    }

    private static bool MaskMatches(string mask, string host)
    {
        var maskIndex = 0;
        var hostIndex = 0;
        var starIndex = -1;
        var hostAfterStar = 0;

        while (hostIndex < host.Length)
        {
            if (maskIndex < mask.Length && mask[maskIndex] == '*')
            {
                starIndex = maskIndex;
                hostAfterStar = hostIndex;
                maskIndex++;
                continue;
            }

            if (maskIndex < mask.Length && SameCharacter(mask, maskIndex, host, hostIndex))
            {
                maskIndex++;
                hostIndex++;
                continue;
            }

            if (starIndex < 0)
            {
                return false;
            }

            hostAfterStar++;
            maskIndex = starIndex + 1;
            hostIndex = hostAfterStar;
        }

        while (maskIndex < mask.Length && mask[maskIndex] == '*')
        {
            maskIndex++;
        }

        return maskIndex == mask.Length;
    }

    private static bool SameCharacter(string left, int leftIndex, string right, int rightIndex)
        => string.Compare(
            left,
            leftIndex,
            right,
            rightIndex,
            1,
            StringComparison.OrdinalIgnoreCase) == 0;

    private static int LiteralLength(string mask)
    {
        var length = 0;
        foreach (var character in mask)
        {
            if (character != '*')
            {
                length++;
            }
        }

        return length;
    }
}
