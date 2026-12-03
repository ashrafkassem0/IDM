using System.Diagnostics;
using System.Text;

namespace Idm.Domain.Intake;

/// <summary>
/// One download request. Construction copies the supplied text and does not
/// resolve a host, open a socket, or touch a file.
/// </summary>
[DebuggerDisplay("{ToString(),nq}")]
public sealed record DownloadIntent
{
    /// <summary>
    /// Stores a download address and the context that arrived with it.
    /// The address is kept as text; this type does not parse or contact it.
    /// </summary>
    public DownloadIntent(
        string url,
        IntentSource source,
        string? referrer = null,
        string? userAgent = null,
        string? suggestedFileName = null,
        string? cookieHeader = null,
        string? proxyId = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        Url = url;
        Source = source;
        Referrer = referrer;
        UserAgent = userAgent;
        SuggestedFileName = suggestedFileName;
        CookieHeader = cookieHeader;
        ProxyId = proxyId;
    }

    /// <summary>Download address, stored as text.</summary>
    public string Url { get; init; }

    /// <summary>Where the intent came from.</summary>
    public IntentSource Source { get; init; }

    /// <summary>Page that referred this download, when the caller knows it.</summary>
    public string? Referrer { get; init; }

    /// <summary>User agent to send with the request, when the caller knows it.</summary>
    public string? UserAgent { get; init; }

    /// <summary>File name suggested by the caller, when one was supplied.</summary>
    public string? SuggestedFileName { get; init; }

    /// <summary>
    /// Cookie request header for this download. It stays on the intent and is
    /// omitted from <see cref="ToString"/> and from the debugger display.
    /// </summary>
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    [field: DebuggerBrowsable(DebuggerBrowsableState.Never)]
    public string? CookieHeader { get; init; }

    /// <summary>Proxy identifier chosen for this download, when one was supplied.</summary>
    public string? ProxyId { get; init; }

    /// <summary>
    /// Diagnostic text for logs and the debugger. The cookie header value is never included.
    /// </summary>
    public override string ToString()
    {
        var builder = new StringBuilder();
        builder.Append(nameof(DownloadIntent));
        builder.Append(" { ");
        if (PrintMembers(builder))
        {
            builder.Append(' ');
        }

        builder.Append('}');
        return builder.ToString();
    }

    /// <summary>
    /// Writes the members shown in diagnostic text.
    /// <see cref="CookieHeader"/> is intentionally absent.
    /// </summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(nameof(Url));
        builder.Append(" = ");
        builder.Append(Url);
        builder.Append(", ");
        builder.Append(nameof(Source));
        builder.Append(" = ");
        builder.Append(Source);
        builder.Append(", ");
        builder.Append(nameof(Referrer));
        builder.Append(" = ");
        builder.Append(Referrer);
        builder.Append(", ");
        builder.Append(nameof(UserAgent));
        builder.Append(" = ");
        builder.Append(UserAgent);
        builder.Append(", ");
        builder.Append(nameof(SuggestedFileName));
        builder.Append(" = ");
        builder.Append(SuggestedFileName);
        builder.Append(", ");
        builder.Append(nameof(ProxyId));
        builder.Append(" = ");
        builder.Append(ProxyId);
        return true;
    }
}
