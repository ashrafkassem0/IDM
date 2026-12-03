using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// Checks a download address before a task is created.
/// Leading and trailing whitespace is removed first. Only http, https, ftp, and mms pass.
/// mms is part of this contract; the transfer engine reports an unimplemented connector later.
/// Invalid addresses return a failed result. This method does not open a socket or a file.
/// </summary>
public static class IntentValidator
{
    private const string NotAbsoluteError = "The address is not absolute.";

    private const string EmptyHostError = "The address host is empty.";

    private const string InvalidAddressError = "The address is not a valid absolute URL.";

    /// <summary>
    /// Trims <paramref name="intent"/>'s address and checks its scheme and host.
    /// </summary>
    public static IntentValidationResult Validate(DownloadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);

        var address = intent.Url.Trim();
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return Complete(intent, address, uri.Scheme, uri.Host, uriAccepted: true);
        }

        // System.Uri rejects an empty http, https, or ftp authority (https:///no-host)
        // instead of returning an empty host. Read the authority from the text so that
        // case stays an empty-host failure, distinct from a relative address.
        if (!TrySplitScheme(address, out var scheme, out var remainder))
        {
            return IntentValidationResult.Failure(NotAbsoluteError);
        }

        return Complete(intent, address, scheme, ReadHost(remainder), uriAccepted: false);
    }

    private static IntentValidationResult Complete(
        DownloadIntent intent,
        string address,
        string scheme,
        string host,
        bool uriAccepted)
    {
        var schemeError = IsAllowedScheme(scheme) ? null : SchemeNotAllowedError(scheme);
        var hostError = string.IsNullOrEmpty(host) ? EmptyHostError : null;

        if (schemeError is not null && hostError is not null)
        {
            return IntentValidationResult.Failure(schemeError, hostError);
        }

        if (schemeError is not null)
        {
            return IntentValidationResult.Failure(schemeError);
        }

        if (hostError is not null)
        {
            return IntentValidationResult.Failure(hostError);
        }

        if (!uriAccepted)
        {
            return IntentValidationResult.Failure(InvalidAddressError);
        }

        var accepted = string.Equals(intent.Url, address, StringComparison.Ordinal)
            ? intent
            : intent with { Url = address };

        return IntentValidationResult.Success(accepted);
    }

    private static bool IsAllowedScheme(string scheme)
    {
        return scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("mms", StringComparison.OrdinalIgnoreCase);
    }

    private static string SchemeNotAllowedError(string scheme)
    {
        return $"Scheme '{scheme}' is not an accepted download scheme.";
    }

    private static bool TrySplitScheme(string address, out string scheme, out string remainder)
    {
        scheme = string.Empty;
        remainder = string.Empty;

        var colon = address.IndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        var candidate = address[..colon];
        if (!IsSchemeToken(candidate))
        {
            return false;
        }

        scheme = candidate;
        remainder = address[(colon + 1)..];
        return true;
    }

    private static bool IsSchemeToken(string scheme)
    {
        if (scheme.Length == 0 || !char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        for (var index = 1; index < scheme.Length; index++)
        {
            var character = scheme[index];
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string ReadHost(string remainder)
    {
        if (!remainder.StartsWith("//", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var authority = remainder[2..];
        var delimiter = IndexOfAuthorityDelimiter(authority);
        if (delimiter >= 0)
        {
            authority = authority[..delimiter];
        }

        var userInfo = authority.LastIndexOf('@');
        if (userInfo >= 0)
        {
            authority = authority[(userInfo + 1)..];
        }

        if (authority.Length == 0)
        {
            return string.Empty;
        }

        if (authority[0] == '[')
        {
            var end = authority.IndexOf(']');
            if (end > 1)
            {
                return authority[1..end];
            }

            if (end == 1)
            {
                return string.Empty;
            }

            return authority;
        }

        var port = authority.LastIndexOf(':');
        if (port >= 0)
        {
            return authority[..port];
        }

        return authority;
    }

    private static int IndexOfAuthorityDelimiter(string authority)
    {
        for (var index = 0; index < authority.Length; index++)
        {
            var character = authority[index];
            if (character is '/' or '?' or '#')
            {
                return index;
            }
        }

        return -1;
    }
}

/// <summary>
/// Outcome of checking one download address. Failure is a list of errors, not an exception.
/// On success, <see cref="Intent"/> carries the same request with a trimmed address.
/// </summary>
public sealed class IntentValidationResult
{
    private static readonly IReadOnlyList<string> _noErrors = [];

    private IntentValidationResult(DownloadIntent? intent, IReadOnlyList<string> errors)
    {
        Intent = intent;
        Errors = errors;
    }

    /// <summary>True when the address is an accepted absolute download URL.</summary>
    public bool Succeeded => Intent is not null;

    /// <summary>The intent with its address trimmed, when <see cref="Succeeded"/> is true.</summary>
    public DownloadIntent? Intent { get; }

    /// <summary>Empty on success. One or more messages when the address is rejected.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>A successful check of <paramref name="intent"/>.</summary>
    public static IntentValidationResult Success(DownloadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return new IntentValidationResult(intent, _noErrors);
    }

    /// <summary>A rejected address. At least one error is required.</summary>
    public static IntentValidationResult Failure(params string[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0)
        {
            throw new ArgumentException("A failed validation needs at least one error.", nameof(errors));
        }

        var copy = new string[errors.Length];
        for (var index = 0; index < errors.Length; index++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(errors[index]);
            copy[index] = errors[index];
        }

        return new IntentValidationResult(null, copy);
    }
}
