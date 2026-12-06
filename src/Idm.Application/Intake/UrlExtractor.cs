using System.Text;
using System.Text.RegularExpressions;

namespace Idm.Application.Intake;

/// <summary>
/// Finds download addresses inside text.
/// The expression accepts only http, https, ftp, and mms, the same schemes as <see cref="IntentValidator"/>.
/// Other schemes and surrounding prose are left out.
/// This type does not open a window or a socket, and it does not create a job.
/// </summary>
public static partial class UrlExtractor
{
    private static readonly Encoding Utf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>
    /// Returns each accepted address in <paramref name="text"/>, in appearance order.
    /// A scheme outside http, https, ftp, and mms is not a match.
    /// Null or empty text returns an empty list.
    /// </summary>
    public static IReadOnlyList<string> Extract(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var matches = AddressPattern().Matches(text);
        if (matches.Count == 0)
        {
            return [];
        }

        var urls = new List<string>(matches.Count);
        foreach (Match match in matches)
        {
            var url = Normalize(match.Value);
            if (url is not null)
            {
                urls.Add(url);
            }
        }

        return urls;
    }

    /// <summary>
    /// Reads <paramref name="path"/> as UTF-8 text, then extracts its addresses.
    /// The whole file is decoded before any address is returned.
    /// A read failure, including invalid UTF-8, returns <see cref="UrlFileRead.Failed"/> and no addresses,
    /// so the caller creates no tasks from a partial file.
    /// </summary>
    public static UrlFileRead ReadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            return UrlFileRead.Success(Extract(ReadUtf8(path)));
        }
        catch (IOException)
        {
            return UrlFileRead.Failed();
        }
        catch (UnauthorizedAccessException)
        {
            return UrlFileRead.Failed();
        }
        catch (NotSupportedException)
        {
            return UrlFileRead.Failed();
        }
        catch (ArgumentException)
        {
            return UrlFileRead.Failed();
        }
    }

    /// <summary>
    /// http, https, ftp, and mms only. A longer scheme token such as ftps or file does not match.
    /// </summary>
    [GeneratedRegex(
        @"(?<![A-Za-z0-9+.\-])(?:https|http|ftp|mms)://[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    private static string ReadUtf8(string path)
    {
        var text = Utf8.GetString(File.ReadAllBytes(path));
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            return text[1..];
        }

        return text;
    }

    private static string? Normalize(string match)
    {
        var end = match.Length;
        while (end > 0 && IsDangling(match, end))
        {
            end--;
        }

        if (end == 0)
        {
            return null;
        }

        var scheme = match.IndexOf("://", 0, end, StringComparison.Ordinal);
        if (scheme < 0 || scheme + 3 >= end)
        {
            return null;
        }

        return end == match.Length ? match : match[..end];
    }

    private static bool IsDangling(string value, int end)
    {
        var character = value[end - 1];
        return character switch
        {
            '.' or ',' or ';' or ':' or '!' or '?' => true,
            ')' => IsUnbalancedCloser(value, end, '(', ')'),
            ']' => IsUnbalancedCloser(value, end, '[', ']'),
            '}' => IsUnbalancedCloser(value, end, '{', '}'),
            _ => false,
        };
    }

    private static bool IsUnbalancedCloser(string value, int end, char open, char close)
    {
        var opens = 0;
        var closes = 0;
        for (var index = 0; index < end; index++)
        {
            var character = value[index];
            if (character == open)
            {
                opens++;
            }
            else if (character == close)
            {
                closes++;
            }
        }

        return closes > opens;
    }
}

/// <summary>
/// Outcome of reading one text file for download addresses.
/// Failure carries no addresses, so a caller cannot create a task from a partial read.
/// </summary>
public sealed class UrlFileRead
{
    private static readonly IReadOnlyList<string> Empty = [];

    private UrlFileRead(bool succeeded, IReadOnlyList<string> urls)
    {
        Succeeded = succeeded;
        Urls = urls;
    }

    /// <summary>True when the file was read and decoded as UTF-8.</summary>
    public bool Succeeded { get; }

    /// <summary>Accepted addresses. Empty when <see cref="Succeeded"/> is false.</summary>
    public IReadOnlyList<string> Urls { get; }

    /// <summary>A file that was read. <paramref name="urls"/> is copied.</summary>
    public static UrlFileRead Success(IReadOnlyList<string> urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        var copy = new string[urls.Count];
        for (var index = 0; index < urls.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(urls[index]);
            copy[index] = urls[index];
        }

        return new UrlFileRead(true, copy);
    }

    /// <summary>The file could not be read. No addresses are returned.</summary>
    public static UrlFileRead Failed() => new(false, Empty);
}
