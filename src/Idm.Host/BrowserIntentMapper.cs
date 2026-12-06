using System.Text;
using System.Text.Json;
using Idm.Domain.Intake;

namespace Idm.Host;

/// <summary>
/// Maps one browser native message onto a <see cref="DownloadIntent"/>.
/// Chromium and Firefox use the same fields: url, source, referrer, userAgent, and suggestedFileName.
/// A missing cookie field is allowed. The cookie header is kept only for a user click
/// (<see cref="IntentSource.BrowserClick"/> or <see cref="IntentSource.ContextMenu"/>).
/// This type does not transfer the file and does not open a socket.
/// </summary>
public static class BrowserIntentMapper
{
    public const string UrlField = "url";

    public const string SourceField = "source";

    public const string ReferrerField = "referrer";

    public const string UserAgentField = "userAgent";

    public const string SuggestedFileNameField = "suggestedFileName";

    public const string CookieHeaderField = "cookieHeader";

    public const string MissingUrlError = "The url field is missing.";

    public const string MissingSourceError = "The source field is missing.";

    public const string UnknownSourceError = "The source is not a known intent source.";

    public const string NotAnObjectError = "The message must be a JSON object.";

    public const string MalformedJsonError = "The message is not valid JSON.";

    private static readonly HashSet<string> KnownSources = new(Enum.GetNames<IntentSource>(), StringComparer.Ordinal);

    /// <summary>Maps a JSON object. Failure is a result and does not throw for malformed input.</summary>
    public static BrowserIntentMapResult Map(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return BrowserIntentMapResult.Failure(NotAnObjectError);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return Map(document.RootElement);
        }
        catch (JsonException)
        {
            return BrowserIntentMapResult.Failure(MalformedJsonError);
        }
    }

    /// <summary>Maps the string fields of a native message. A non-string cookie jar is ignored.</summary>
    public static BrowserIntentMapResult Map(NativeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            WriteIfString(writer, message, UrlField);
            WriteIfString(writer, message, SourceField);
            WriteIfString(writer, message, ReferrerField);
            WriteIfString(writer, message, UserAgentField);
            WriteIfString(writer, message, SuggestedFileNameField);
            WriteIfString(writer, message, CookieHeaderField);
            writer.WriteEndObject();
        }

        return Map(Encoding.UTF8.GetString(buffer.ToArray()));
    }

    /// <summary>Maps one JSON object. Extra properties, including a cookie jar, are ignored.</summary>
    public static BrowserIntentMapResult Map(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return BrowserIntentMapResult.Failure(NotAnObjectError);
        }

        if (!TryRequired(root, UrlField, MissingUrlError, out var url, out var urlError))
        {
            return BrowserIntentMapResult.Failure(urlError!);
        }

        if (!TryRequired(root, SourceField, MissingSourceError, out var sourceText, out var sourceError))
        {
            return BrowserIntentMapResult.Failure(sourceError!);
        }

        if (!KnownSources.Contains(sourceText))
        {
            return BrowserIntentMapResult.Failure(UnknownSourceError);
        }

        if (!TryOptional(root, ReferrerField, out var referrer, out var optionalError))
        {
            return BrowserIntentMapResult.Failure(optionalError!);
        }

        if (!TryOptional(root, UserAgentField, out var userAgent, out optionalError))
        {
            return BrowserIntentMapResult.Failure(optionalError!);
        }

        if (!TryOptional(root, SuggestedFileNameField, out var suggestedFileName, out optionalError))
        {
            return BrowserIntentMapResult.Failure(optionalError!);
        }

        if (!TryOptional(root, CookieHeaderField, out var cookieHeader, out optionalError))
        {
            return BrowserIntentMapResult.Failure(optionalError!);
        }

        var source = Enum.Parse<IntentSource>(sourceText);
        if (!IsUserClick(source))
        {
            cookieHeader = null;
        }

        return BrowserIntentMapResult.Success(new DownloadIntent(
            url,
            source,
            referrer: referrer,
            userAgent: userAgent,
            suggestedFileName: suggestedFileName,
            cookieHeader: cookieHeader));
    }

    private static bool IsUserClick(IntentSource source)
    {
        return source is IntentSource.BrowserClick or IntentSource.ContextMenu;
    }

    private static bool TryRequired(
        JsonElement root,
        string name,
        string missingError,
        out string value,
        out string? error)
    {
        value = string.Empty;
        error = null;
        if (!root.TryGetProperty(name, out var property)
            || property.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            error = missingError;
            return false;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            error = MustBeString(name);
            return false;
        }

        var text = property.GetString()?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = missingError;
            return false;
        }

        value = text;
        return true;
    }

    private static bool TryOptional(JsonElement root, string name, out string? value, out string? error)
    {
        value = null;
        error = null;
        if (!root.TryGetProperty(name, out var property)
            || property.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            error = MustBeString(name);
            return false;
        }

        var text = property.GetString()?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        value = text;
        return true;
    }

    private static void WriteIfString(Utf8JsonWriter writer, NativeMessage message, string name)
    {
        if (message.TryGetString(name, out var value))
        {
            writer.WriteString(name, value);
        }
    }

    private static string MustBeString(string name)
    {
        return $"The {name} field must be a string.";
    }
}

/// <summary>
/// Outcome of mapping one browser intent. Failure is a result, not an exception.
/// </summary>
public sealed class BrowserIntentMapResult
{
    private BrowserIntentMapResult(DownloadIntent? intent, string? error)
    {
        Intent = intent;
        Error = error;
    }

    public bool Succeeded => Intent is not null;

    public DownloadIntent? Intent { get; }

    public string? Error { get; }

    public static BrowserIntentMapResult Success(DownloadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return new BrowserIntentMapResult(intent, null);
    }

    public static BrowserIntentMapResult Failure(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new BrowserIntentMapResult(null, error);
    }
}
