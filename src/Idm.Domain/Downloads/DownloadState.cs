namespace Idm.Domain.Downloads;

/// <summary>
/// Lifecycle of one download.
/// </summary>
public enum DownloadState
{
    Created,
    Queued,
    Resolving,
    Downloading,
    Paused,
    Assembling,
    Scanning,
    Completed,
    Failed,
}
