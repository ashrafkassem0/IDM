using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// Decides whether clipboard text is one download address.
/// The input is the text and the capture-extension list. The output is a
/// <see cref="IntentSource.Clipboard"/> intent, or nothing.
/// An empty extension list means clipboard watching is off.
/// Text without an http, https, ftp, or mms scheme is ignored, including plain text.
/// A supported address is kept only when its file extension is in the list.
/// This method does not read the clipboard, open a window, or create a job.
/// </summary>
public static class ClipboardIntake
{
    /// <summary>
    /// Returns a clipboard intent when <paramref name="text"/> is one supported
    /// address whose file extension is listed in <paramref name="extensions"/>.
    /// Returns null for empty text, an empty extension list, a missing scheme,
    /// a scheme outside the download contract, or an extension that is not listed.
    /// </summary>
    /// <param name="text">Clipboard text. Null and blank text are ignored.</param>
    /// <param name="extensions">
    /// Watched extensions from <see cref="Idm.Domain.Settings.AppSettings.CaptureExtensions"/>.
    /// A leading dot is ignored. The match is case-insensitive. An empty list turns watching off.
    /// </param>
    public static DownloadIntent? Read(string? text, IReadOnlyList<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        if (string.IsNullOrWhiteSpace(text) || extensions.Count == 0)
        {
            return null;
        }

        var validation = IntentValidator.Validate(new DownloadIntent(text, IntentSource.Clipboard));
        if (!validation.Succeeded || validation.Intent is null)
        {
            return null;
        }

        var accepted = validation.Intent;
        if (!IsWatched(accepted.Url, extensions))
        {
            return null;
        }

        return accepted;
    }

    /// <summary>
    /// The file name is the last path segment. The query and fragment are not part of the name.
    /// A name with no dot, a leading dot, or a trailing dot has no extension.
    /// </summary>
    private static bool IsWatched(string address, IReadOnlyList<string> extensions)
    {
        var extension = ExtensionOf(address);
        if (extension is null)
        {
            return false;
        }

        foreach (var listed in extensions)
        {
            if (string.IsNullOrWhiteSpace(listed))
            {
                continue;
            }

            var core = WithoutLeadingDots(listed.Trim());
            if (core.Length > 0 && core.Equals(extension, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtensionOf(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var path = uri.AbsolutePath;
        var slash = path.LastIndexOf('/');
        var name = slash >= 0 ? path[(slash + 1)..] : path;
        var dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
        {
            return null;
        }

        return name[(dot + 1)..];
    }

    private static string WithoutLeadingDots(string value)
    {
        var start = 0;
        while (start < value.Length && value[start] == '.')
        {
            start++;
        }

        return value[start..];
    }
}
