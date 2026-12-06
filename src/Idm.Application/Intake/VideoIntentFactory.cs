using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// Builds one <see cref="IntentSource.VideoPanel"/> intent from a media address the page already requested.
/// The page address is the referrer. The media address is the download URL.
/// A file name the server sent is the suggestion. Otherwise the page title is the suggestion.
/// The existing file-info dialog edits that name. This type does not open a dialog.
/// The intent is the whole file from the first byte. No range, offset, or segment is stored.
/// This type does not open a socket, download the file, or build a video-host address from an id.
/// </summary>
public static class VideoIntentFactory
{
    /// <summary>
    /// Creates the intent.
    /// <paramref name="mediaUrl"/> is the file address and becomes <see cref="DownloadIntent.Url"/>.
    /// <paramref name="pageAddress"/> is the page that requested the file and becomes <see cref="DownloadIntent.Referrer"/>.
    /// <paramref name="serverFileName"/> is used when the server sent one.
    /// <paramref name="pageTitle"/> is used only when that server name is missing.
    /// </summary>
    public static DownloadIntent Create(
        string mediaUrl,
        string pageAddress,
        string? serverFileName = null,
        string? pageTitle = null,
        string? userAgent = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageAddress);

        return new DownloadIntent(
            mediaUrl.Trim(),
            IntentSource.VideoPanel,
            referrer: pageAddress.Trim(),
            userAgent: BlankToNull(userAgent),
            suggestedFileName: SuggestedName(serverFileName, pageTitle));
    }

    private static string? SuggestedName(string? serverFileName, string? pageTitle)
    {
        var server = BlankToNull(serverFileName);
        if (server is not null)
        {
            return server;
        }

        return BlankToNull(pageTitle);
    }

    private static string? BlankToNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
