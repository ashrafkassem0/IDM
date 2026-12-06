using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Raised after a temp file is in the category folder.
/// The notice does not mean a virus scanner ran.
/// </summary>
public sealed class DownloadCompletedEventArgs : EventArgs
{
    /// <summary>
    /// Records the finished job, the path the file was moved to, and when completion was published.
    /// </summary>
    public DownloadCompletedEventArgs(DownloadJob job, string finalPath, DateTimeOffset completedAt)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);
        Job = job;
        JobId = job.Id;
        FinalPath = finalPath;
        CompletedAt = completedAt;
    }

    /// <summary>Job that finished. A listener may record a scan result on this instance.</summary>
    public DownloadJob Job { get; }

    /// <summary>Identifier of <see cref="Job"/>.</summary>
    public Guid JobId { get; }

    /// <summary>Path of the file in the category folder, including a <c>_2</c> suffix when one was required.</summary>
    public string FinalPath { get; }

    /// <summary>UTC time when this completion was published.</summary>
    public DateTimeOffset CompletedAt { get; }
}

/// <summary>
/// One place that publishes download completion.
/// The UI and the queue subscribe here. This contract does not scan a file.
/// </summary>
public interface IDownloadEvents
{
    /// <summary>
    /// Raised after a job is published as finished.
    /// Each job id is delivered once. A listener exception is logged and does not stop the other listeners.
    /// </summary>
    event EventHandler<DownloadCompletedEventArgs>? DownloadCompleted;

    /// <summary>
    /// Publishes completion for <paramref name="job"/> at <paramref name="finalPath"/>.
    /// Sets <see cref="DownloadJob.State"/> to <see cref="DownloadState.Scanning"/> when
    /// <paramref name="virusScanningEnabled"/> is true, otherwise to <see cref="DownloadState.Completed"/>.
    /// A second call for the same job id is ignored.
    /// </summary>
    /// <param name="virusScanningEnabled">
    /// Chooses Scanning instead of Completed. The publisher does not start a virus scanner.
    /// </param>
    void PublishCompleted(DownloadJob job, string finalPath, bool virusScanningEnabled = false);
}

/// <summary>
/// Records a completion-listener failure. The test supplies a fake.
/// </summary>
public interface IDownloadEventLogger
{
    /// <summary>
    /// Records <paramref name="error"/>.
    /// <paramref name="message"/> is the log line and must not contain the finished file path.
    /// </summary>
    void LogError(string message, Exception error);
}
