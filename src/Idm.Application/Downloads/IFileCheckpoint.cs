using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Pushes the bytes of a download's temp file to disk.
/// A checkpoint must not be stored until <see cref="FlushAsync"/> completes.
/// </summary>
public interface IFileCheckpoint
{
    /// <summary>
    /// Flushes the temp file for <paramref name="job"/> so the received bytes are durable.
    /// </summary>
    Task FlushAsync(DownloadJob job, CancellationToken cancellationToken);
}
