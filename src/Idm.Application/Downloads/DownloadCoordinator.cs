using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Applies download commands to a job and its temporary file.
/// This type does not open a connection.
/// </summary>
public sealed class DownloadCoordinator : IDownloadCoordinator
{
    private readonly IDownloadRepository _repository;
    private readonly HashSet<Guid> _suppressCompletion = [];

    /// <summary>
    /// Stores jobs through <paramref name="repository"/>.
    /// </summary>
    public DownloadCoordinator(IDownloadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    /// <inheritdoc />
    public void AddJob()
    {
    }

    /// <inheritdoc />
    public DownloadState StartJob(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        switch (job.State)
        {
            case DownloadState.Created:
            case DownloadState.Queued:
                job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Start);
                Save(job);
                break;
            case DownloadState.Paused:
                job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Resume);
                Save(job);
                break;
            case DownloadState.Failed:
                job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Retry);
                job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Start);
                Save(job);
                break;
        }

        return job.State;
    }

    /// <inheritdoc />
    public DownloadState StopJob(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.State is DownloadState.Downloading or DownloadState.Resolving)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Pause);
            Save(job);
        }

        return job.State;
    }

    /// <inheritdoc />
    public void StopQueue(Guid queueId)
    {
        _suppressCompletion.Add(queueId);
    }

    /// <inheritdoc />
    public bool IsCompletionSuppressed(Guid queueId)
    {
        return _suppressCompletion.Contains(queueId);
    }

    /// <inheritdoc />
    public void DeleteJob(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.State == DownloadState.Downloading)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Pause);
        }

        DeleteTemporaryFile(job.TempPath, job.FinalPath);
        _repository.Remove(job.Id);
    }

    private void Save(DownloadJob job)
    {
        var stored = _repository.GetById(job.Id);
        if (stored is null)
        {
            return;
        }

        _repository.Update(job, stored.Value.Segments);
    }

    /// <summary>
    /// Deletes the partial file when its path is a different file from the finished path.
    /// </summary>
    private static void DeleteTemporaryFile(string tempPath, string finalPath)
    {
        if (string.IsNullOrWhiteSpace(tempPath))
        {
            return;
        }

        var temporary = Path.GetFullPath(tempPath);
        if (!string.IsNullOrWhiteSpace(finalPath)
            && string.Equals(temporary, Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }
    }
}
