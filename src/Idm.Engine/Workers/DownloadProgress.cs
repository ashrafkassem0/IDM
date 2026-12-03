namespace Idm.Engine.Workers;

/// <summary>
/// Bytes flushed for one pass of <see cref="DownloadWorker"/>.
/// The total is the requested range length when the end byte is known.
/// </summary>
public readonly record struct DownloadProgress
{
    /// <summary>
    /// Creates a progress value.
    /// <paramref name="received"/> counts bytes flushed to disk, not bytes still staged.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="received"/> or <paramref name="total"/> is negative.
    /// </exception>
    public DownloadProgress(long received, long? total = null)
    {
        if (received < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(received),
                received,
                "Received cannot be negative.");
        }

        if (total is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(total),
                total,
                "Total cannot be negative.");
        }

        Received = received;
        Total = total;
    }

    /// <summary>Bytes flushed to disk for this pass. Staged bytes are not included.</summary>
    public long Received { get; }

    /// <summary>Range length when the end byte is known. Null when the read runs to the server's last byte.</summary>
    public long? Total { get; }
}
