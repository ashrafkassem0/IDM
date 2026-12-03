namespace Idm.Domain.Intake;

/// <summary>
/// Where a download intent came from.
/// </summary>
public enum IntentSource
{
    Manual,
    BrowserClick,
    ContextMenu,
    Selection,
    Clipboard,
    DragDrop,
    CommandLine,
    Batch,
    Grabber,
    VideoPanel,
}
