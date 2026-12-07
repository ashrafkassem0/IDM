namespace Idm.Domain.Downloads;

/// <summary>
/// Trigger that moves a download from one state to another.
/// </summary>
public enum DownloadTrigger
{
    Queue,
    Start,
    Resolved,
    Pause,
    Resume,
    ReadyToAssemble,
    Scan,
    Finish,
    Fail,
    Retry,
}

/// <summary>
/// Legal moves for one download. The function reads only the current state and the trigger.
/// It does not take a job and does not change one.
/// </summary>
public static class DownloadStateMachine
{
    /// <summary>
    /// Returns the state that follows <paramref name="trigger"/> from <paramref name="current"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="trigger"/> is not allowed from <paramref name="current"/>.
    /// </exception>
    public static DownloadState Transition(DownloadState current, DownloadTrigger trigger)
    {
        return (current, trigger) switch
        {
            (DownloadState.Created, DownloadTrigger.Queue) => DownloadState.Queued,
            (DownloadState.Created, DownloadTrigger.Start) => DownloadState.Resolving,
            (DownloadState.Queued, DownloadTrigger.Start) => DownloadState.Resolving,
            (DownloadState.Resolving, DownloadTrigger.Resolved) => DownloadState.Downloading,
            (DownloadState.Resolving, DownloadTrigger.Fail) => DownloadState.Failed,
            (DownloadState.Resolving, DownloadTrigger.Pause) => DownloadState.Paused,
            (DownloadState.Downloading, DownloadTrigger.Pause) => DownloadState.Paused,
            (DownloadState.Downloading, DownloadTrigger.ReadyToAssemble) => DownloadState.Assembling,
            (DownloadState.Downloading, DownloadTrigger.Fail) => DownloadState.Failed,
            (DownloadState.Paused, DownloadTrigger.Resume) => DownloadState.Resolving,
            (DownloadState.Assembling, DownloadTrigger.Scan) => DownloadState.Scanning,
            (DownloadState.Assembling, DownloadTrigger.Finish) => DownloadState.Completed,
            (DownloadState.Scanning, DownloadTrigger.Finish) => DownloadState.Completed,
            (DownloadState.Failed, DownloadTrigger.Retry) => DownloadState.Queued,
            _ => throw new InvalidOperationException(
                $"Transition {trigger} is not allowed from {current}."),
        };
    }
}
