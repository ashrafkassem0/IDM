using System.Diagnostics;
using Idm.Domain.Settings;

namespace Idm.Application.Network;

/// <summary>Which rule selected a <see cref="ProxyRoute"/>.</summary>
public enum ProxyRouteKind
{
    /// <summary>No proxy. The connection is direct.</summary>
    Direct,

    /// <summary>Browser proxy attached to this download only.</summary>
    Intent,

    /// <summary>Automatic configuration script.</summary>
    Script,

    /// <summary>System proxy string already copied into settings.</summary>
    System,

    /// <summary>Manual proxy for the address scheme.</summary>
    Manual,
}

/// <summary>
/// The proxy a later handler should use. Creating this value does not open a socket.
/// The engine applies it. This task only chooses it.
/// </summary>
[DebuggerDisplay("{ToString(),nq}")]
public sealed record ProxyRoute
{
    /// <summary>A connection that does not use a proxy.</summary>
    public static ProxyRoute Direct { get; } = new(ProxyRouteKind.Direct, null);

    /// <summary>
    /// Stores the selected rule and the proxy text that goes with it.
    /// A direct route has no proxy text.
    /// </summary>
    /// <param name="kind">Rule that won.</param>
    /// <param name="proxy">Proxy address, script, or copied system string. Null only for <see cref="ProxyRouteKind.Direct"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined kind.</exception>
    /// <exception cref="ArgumentException">
    /// A direct route carried proxy text, or another kind had no proxy text.
    /// </exception>
    public ProxyRoute(ProxyRouteKind kind, string? proxy)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Route kind is not defined.");
        }

        if (kind == ProxyRouteKind.Direct)
        {
            if (!string.IsNullOrWhiteSpace(proxy))
            {
                throw new ArgumentException("A direct route has no proxy.", nameof(proxy));
            }

            Kind = kind;
            Proxy = null;
            return;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(proxy);
        Kind = kind;
        Proxy = proxy.Trim();
    }

    /// <summary>Rule that selected this route.</summary>
    public ProxyRouteKind Kind { get; }

    /// <summary>
    /// Proxy address, configuration script, or copied system proxy.
    /// Null when <see cref="Kind"/> is <see cref="ProxyRouteKind.Direct"/>.
    /// This is not a password field. User info in the text is left out of <see cref="ToString"/>.
    /// </summary>
    public string? Proxy { get; }

    /// <summary>
    /// Diagnostic text. A password carried inside the proxy text is omitted.
    /// </summary>
    public override string ToString()
    {
        if (Kind == ProxyRouteKind.Direct || Proxy is null)
        {
            return $"ProxyRoute {{ Kind = {Kind} }}";
        }

        return $"ProxyRoute {{ Kind = {Kind}, Proxy = {WithoutUserInfo(Proxy)} }}";
    }

    /// <summary>Drops <c>user:secret@</c> from the authority so a log line has no password.</summary>
    private static string WithoutUserInfo(string value)
    {
        var schemeMark = value.IndexOf("://", StringComparison.Ordinal);
        var authorityStart = schemeMark >= 0 ? schemeMark + 3 : 0;
        var at = value.IndexOf('@', authorityStart);
        if (at < 0)
        {
            return value;
        }

        var slash = value.IndexOf('/', authorityStart);
        if (slash >= 0 && slash < at)
        {
            return value;
        }

        var prefix = schemeMark >= 0 ? value[..authorityStart] : string.Empty;
        return prefix + value[(at + 1)..];
    }
}

/// <summary>
/// Chooses the proxy for one address.
/// The order is the bypass list, then the intent's browser proxy, then the configuration script,
/// then the copied system proxy, then the manual proxy for the address scheme.
/// The result is a route. This type does not open a socket, read the operating system, or write settings.
/// </summary>
public static class ProxyResolver
{
    /// <summary>
    /// Selects the route for <paramref name="address"/>.
    /// </summary>
    /// <param name="address">Download address. It is read as text and is not contacted.</param>
    /// <param name="settings">Bypass list, script, copied system proxy, and per-scheme proxies.</param>
    /// <param name="useIntentProxy">
    /// True when this download asked to use the browser proxy.
    /// That proxy applies only to this call. It is not written to <paramref name="settings"/>.
    /// A blank <paramref name="intentProxy"/> then means the browser used a direct connection.
    /// </param>
    /// <param name="intentProxy">Proxy the browser attached, when <paramref name="useIntentProxy"/> is true.</param>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="address"/> is blank.</exception>
    public static ProxyRoute Resolve(
        string address,
        AppSettings settings,
        bool useIntentProxy = false,
        string? intentProxy = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new ArgumentException("An address is required.", nameof(address));
        }

        if (IsBypassed(address, settings.ProxyBypass))
        {
            return ProxyRoute.Direct;
        }

        if (useIntentProxy)
        {
            if (string.IsNullOrWhiteSpace(intentProxy))
            {
                return ProxyRoute.Direct;
            }

            return new ProxyRoute(ProxyRouteKind.Intent, intentProxy);
        }

        if (!string.IsNullOrWhiteSpace(settings.ProxyScript))
        {
            return new ProxyRoute(ProxyRouteKind.Script, settings.ProxyScript);
        }

        if (!string.IsNullOrWhiteSpace(settings.SystemProxy))
        {
            return new ProxyRoute(ProxyRouteKind.System, settings.SystemProxy);
        }

        var manual = ManualFor(address, settings.SchemeProxies);
        if (manual is not null)
        {
            return new ProxyRoute(ProxyRouteKind.Manual, manual);
        }

        return ProxyRoute.Direct;
    }

    private static string? ManualFor(string address, IReadOnlyList<SchemeProxy> proxies)
    {
        var scheme = SchemeOf(address);
        if (scheme is null)
        {
            return null;
        }

        foreach (var proxy in proxies)
        {
            if (string.Equals(proxy.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
            {
                return proxy.Address;
            }
        }

        return null;
    }

    private static bool IsBypassed(string address, IReadOnlyList<string> bypass)
    {
        var trimmedAddress = address.Trim();
        foreach (var entry in bypass)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var pattern = entry.Trim();
            if (IsAddressPattern(pattern))
            {
                if (WildcardMatches(pattern, trimmedAddress))
                {
                    return true;
                }

                continue;
            }

            var host = HostOf(trimmedAddress);
            var patternHost = HostOf(pattern) ?? pattern;
            if (host is not null && WildcardMatches(patternHost, host))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A pattern with a scheme or a path is compared with the whole address. Anything else is a host.</summary>
    private static bool IsAddressPattern(string pattern)
        => pattern.Contains("://", StringComparison.Ordinal) || pattern.Contains('/');

    private static string? SchemeOf(string address)
    {
        var text = address.Trim();
        var mark = text.IndexOf("://", StringComparison.Ordinal);
        if (mark <= 0)
        {
            return null;
        }

        var scheme = text[..mark];
        foreach (var character in scheme)
        {
            if (char.IsWhiteSpace(character) || character is '/' or '?' or '#' or '@')
            {
                return null;
            }
        }

        return scheme;
    }

    private static string? HostOf(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var body = text;
        var schemeMark = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeMark >= 0)
        {
            body = text[(schemeMark + 3)..];
        }
        else if (text.StartsWith("//", StringComparison.Ordinal))
        {
            body = text[2..];
        }

        var end = body.Length;
        for (var index = 0; index < body.Length; index++)
        {
            if (body[index] is '/' or '?' or '#')
            {
                end = index;
                break;
            }
        }

        var authority = body[..end];
        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            authority = authority[(at + 1)..];
        }

        if (authority.Length == 0)
        {
            return null;
        }

        if (authority[0] == '[')
        {
            var close = authority.IndexOf(']');
            return close > 1 ? authority[1..close] : null;
        }

        var colon = authority.LastIndexOf(':');
        if (colon > 0 && IsPort(authority[(colon + 1)..]))
        {
            authority = authority[..colon];
        }

        return authority.Length == 0 ? null : authority;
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

    /// <summary><c>*</c> matches any number of characters. Comparison ignores case.</summary>
    private static bool WildcardMatches(string pattern, string text)
    {
        var patternIndex = 0;
        var textIndex = 0;
        var starIndex = -1;
        var textAfterStar = 0;

        while (textIndex < text.Length)
        {
            if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starIndex = patternIndex;
                textAfterStar = textIndex;
                patternIndex++;
                continue;
            }

            if (patternIndex < pattern.Length && SameCharacter(pattern, patternIndex, text, textIndex))
            {
                patternIndex++;
                textIndex++;
                continue;
            }

            if (starIndex < 0)
            {
                return false;
            }

            textAfterStar++;
            patternIndex = starIndex + 1;
            textIndex = textAfterStar;
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    private static bool SameCharacter(string pattern, int patternIndex, string text, int textIndex)
        => string.Compare(
            pattern,
            patternIndex,
            text,
            textIndex,
            1,
            StringComparison.OrdinalIgnoreCase) == 0;
}
