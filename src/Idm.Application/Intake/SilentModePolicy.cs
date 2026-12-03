namespace Idm.Application.Intake;

/// <summary>
/// Which download dialogs the interface may open.
/// This value does not open a window.
/// </summary>
public sealed class DownloadDialogVisibility
{
    /// <summary>
    /// Stores the three dialogs a download may show.
    /// </summary>
    public DownloadDialogVisibility(bool showFileInfo, bool showProgress, bool showCompletion)
    {
        ShowFileInfo = showFileInfo;
        ShowProgress = showProgress;
        ShowCompletion = showCompletion;
    }

    /// <summary>File-info dialog. Hidden while silent mode is on.</summary>
    public bool ShowFileInfo { get; }

    /// <summary>Progress dialog. Hidden while silent mode is on.</summary>
    public bool ShowProgress { get; }

    /// <summary>Completion dialog. Hidden while silent mode is on.</summary>
    public bool ShowCompletion { get; }
}

/// <summary>
/// Maps <see cref="Idm.Domain.Settings.AppSettings.SilentMode"/> to the download dialogs that may open.
/// Silent mode hides the file-info, progress, and completion dialogs.
/// When silent mode is off, the file-info dialog is shown.
/// The caller then saves into the suggested category folder and creates no windows.
/// This type does not open a window, a socket, or a file.
/// </summary>
public static class SilentModePolicy
{
    /// <summary>
    /// Returns the dialogs to show for the silent-mode setting.
    /// </summary>
    /// <param name="silentMode">
    /// <see cref="Idm.Domain.Settings.AppSettings.SilentMode"/>.
    /// No other setting is read, and nothing here opens a window.
    /// </param>
    public static DownloadDialogVisibility Decide(bool silentMode)
    {
        if (silentMode)
        {
            return new DownloadDialogVisibility(
                showFileInfo: false,
                showProgress: false,
                showCompletion: false);
        }

        return new DownloadDialogVisibility(
            showFileInfo: true,
            showProgress: true,
            showCompletion: true);
    }
}
