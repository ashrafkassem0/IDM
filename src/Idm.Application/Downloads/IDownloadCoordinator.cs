using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Starts, stops, and deletes downloads for the main window.
/// Callers stay off the engine. No method opens a connection.
/// </summary>
public interface IDownloadCoordinator
{
    /// <summary>
    /// Accepts a request to add a download.
    /// The address is collected later. No job row is created here.
    /// </summary>
    void AddJob();

    /// <summary>
    /// Moves <paramref name="job"/> toward <see cref="DownloadState.Resolving"/>.
    /// Created and queued jobs start. A paused job resumes. A failed job is queued again and then started.
    /// A job that is already resolving, downloading, assembling, scanning, or completed keeps its state.
    /// </summary>
    DownloadState StartJob(DownloadJob job);

    /// <summary>
    /// Pauses a downloading or resolving job.
    /// Any other state is left as it is.
    /// </summary>
    DownloadState StopJob(DownloadJob job);

    /// <summary>
    /// Stops <paramref name="queueId"/> and sets suppressCompletion so its end action will not run.
    /// </summary>
    void StopQueue(Guid queueId);

    /// <summary>
    /// True after <see cref="StopQueue"/> for <paramref name="queueId"/>.
    /// The queue end action must not run while this is true.
    /// </summary>
    bool IsCompletionSuppressed(Guid queueId);

    /// <summary>
    /// Stops the transfer, removes the job row, and deletes the temporary file.
    /// The finished file stays on disk.
    /// </summary>
    void DeleteJob(DownloadJob job);
}
