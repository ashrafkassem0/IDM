using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Stores a download checkpoint only after the temp file has been flushed.
/// The repository is not called when <see cref="IFileCheckpoint.FlushAsync"/> fails,
/// so SQLite never records an offset whose bytes are not yet on disk.
/// </summary>
public sealed class DownloadCheckpoint
{
    private readonly IFileCheckpoint _fileCheckpoint;
    private readonly IDownloadRepository _repository;

    /// <summary>
    /// Creates a checkpoint writer for an existing job.
    /// </summary>
    public DownloadCheckpoint(IFileCheckpoint fileCheckpoint, IDownloadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(fileCheckpoint);
        ArgumentNullException.ThrowIfNull(repository);

        _fileCheckpoint = fileCheckpoint;
        _repository = repository;
    }

    /// <summary>
    /// Flushes <paramref name="job"/>, then updates that job and <paramref name="segments"/>.
    /// </summary>
    public async Task SaveAsync(
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        await _fileCheckpoint.FlushAsync(job, cancellationToken).ConfigureAwait(false);
        _repository.Update(job, segments);
    }
}
