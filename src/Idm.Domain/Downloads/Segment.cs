namespace Idm.Domain.Downloads;

/// <summary>
/// Progress of one byte span inside a download.
/// </summary>
public enum SegmentState
{
    Pending,
    Active,
    Complete,
    Failed,
}

/// <summary>
/// One contiguous piece of a <see cref="DownloadJob"/>.
/// This type does not read a socket or a file.
/// </summary>
public sealed class Segment
{
    /// <summary>
    /// Creates a segment that belongs to one job.
    /// <paramref name="start"/> and <paramref name="end"/> follow <see cref="ByteRange"/>.
    /// </summary>
    public Segment(
        Guid downloadId,
        long start,
        long end,
        long received = 0,
        SegmentState state = SegmentState.Pending,
        string? owner = null)
    {
        Range = new ByteRange(start, end);
        DownloadId = downloadId;
        Received = received;
        State = state;
        Owner = owner;
    }

    /// <summary>Job this segment belongs to.</summary>
    public Guid DownloadId { get; set; }

    /// <summary>Inclusive byte span.</summary>
    public ByteRange Range { get; set; }

    /// <summary>First byte, inclusive.</summary>
    public long Start => Range.Start;

    /// <summary>Last byte, inclusive.</summary>
    public long End => Range.End;

    /// <summary>Bytes already received in this span.</summary>
    public long Received { get; set; }

    /// <summary>Whether the span is waiting, transferring, done, or failed.</summary>
    public SegmentState State { get; set; }

    /// <summary>Worker that owns this span, when one is assigned.</summary>
    public string? Owner { get; set; }
}
