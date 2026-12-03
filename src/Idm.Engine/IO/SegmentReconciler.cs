using Idm.Domain.Downloads;

namespace Idm.Engine.IO;

/// <summary>
/// Aligns a segment map with the bytes actually present in the temp file.
/// A segment claims a prefix of its inclusive span: resume continues at <c>Start + Received</c>.
/// Claims that run past the file are clipped. A longer file does not raise <see cref="Segment.Received"/>
/// unless the extra bytes continue exactly one reserved span and that span is the only one that contains them.
/// The corrected job and segments are stored only by the callback supplied at construction.
/// This type does not open a connection.
/// </summary>
public sealed class SegmentReconciler
{
    private readonly Func<DownloadJob, IReadOnlyList<Segment>, CancellationToken, Task> _saveAsync;

    /// <summary>
    /// Creates a reconciler that persists through <paramref name="saveAsync"/>.
    /// The production caller passes <c>DownloadCheckpoint.SaveAsync</c>, so the file is flushed
    /// before the map is stored.
    /// </summary>
    public SegmentReconciler(
        Func<DownloadJob, IReadOnlyList<Segment>, CancellationToken, Task> saveAsync)
    {
        ArgumentNullException.ThrowIfNull(saveAsync);
        _saveAsync = saveAsync;
    }

    /// <summary>
    /// Clips <paramref name="segments"/> to the length of <paramref name="tempFilePath"/>,
    /// then passes the corrected <paramref name="job"/> and segments to the save callback.
    /// A missing file has durable length 0, so every <see cref="Segment.Received"/> becomes 0.
    /// </summary>
    public async Task ReconcileAsync(
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        string tempFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempFilePath);
        cancellationToken.ThrowIfCancellationRequested();

        var priorReceived = new long[segments.Count];
        for (var i = 0; i < segments.Count; i++)
        {
            ArgumentNullException.ThrowIfNull(segments[i]);
            priorReceived[i] = segments[i].Received;
        }

        var priorJobReceived = job.ReceivedBytes;
        try
        {
            Apply(job, segments, DurableLength(tempFilePath));
            await _saveAsync(job, segments, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The callback persists only after a successful flush. A failed flush must
            // leave the map where it was, in memory and in the repository.
            job.ReceivedBytes = priorJobReceived;
            for (var i = 0; i < segments.Count; i++)
            {
                segments[i].Received = priorReceived[i];
            }

            throw;
        }
    }

    private static void Apply(DownloadJob job, IReadOnlyList<Segment> segments, long durableLength)
    {
        foreach (var segment in segments)
        {
            segment.Received = ClipReceived(segment, durableLength);
        }

        ExtendUnambiguousSuffix(segments, durableLength, job.TotalBytes);

        long received = 0;
        foreach (var segment in segments)
        {
            received += segment.Received;
        }

        job.ReceivedBytes = received;
    }

    /// <summary>
    /// Bytes of <paramref name="segment"/> that fit in both its inclusive span and the file.
    /// </summary>
    private static long ClipReceived(Segment segment, long durableLength)
    {
        var received = segment.Received;
        if (received <= 0 || segment.Start >= durableLength)
        {
            return 0;
        }

        var roomInFile = durableLength - segment.Start;
        if (received > roomInFile)
        {
            received = roomInFile;
        }

        var roomInSpan = SpanLength(segment);
        if (received > roomInSpan)
        {
            received = roomInSpan;
        }

        return received;
    }

    /// <summary>
    /// Raises one segment when the file ends inside that segment, the bytes before the file end
    /// are already claimed with no holes, and no other reserved span contains the extra bytes.
    /// A file that already reaches <paramref name="totalBytes"/> is a reservation, not proof of new bytes.
    /// </summary>
    private static void ExtendUnambiguousSuffix(
        IReadOnlyList<Segment> segments,
        long durableLength,
        long totalBytes)
    {
        if (durableLength <= 0 || (totalBytes > 0 && durableLength >= totalBytes))
        {
            return;
        }

        var covered = CoveredPrefix(segments, durableLength);
        if (covered < 0 || covered >= durableLength)
        {
            return;
        }

        Segment? owner = null;
        foreach (var segment in segments)
        {
            if (!ReservedOverlaps(segment, covered, durableLength))
            {
                continue;
            }

            var cursor = segment.Start + segment.Received;
            var continuesThisSegment = cursor == covered && FileEndsInside(segment, durableLength);
            if (!continuesThisSegment)
            {
                return;
            }

            if (owner is not null)
            {
                return;
            }

            owner = segment;
        }

        if (owner is null)
        {
            return;
        }

        owner.Received = durableLength - owner.Start;
    }

    /// <summary>
    /// Exclusive end of the claimed prefix that starts at byte 0.
    /// Returns -1 when a hole makes the file tail ambiguous.
    /// </summary>
    private static long CoveredPrefix(IReadOnlyList<Segment> segments, long durableLength)
    {
        var claims = new List<(long Start, long End)>(segments.Count);
        foreach (var segment in segments)
        {
            if (segment.Received <= 0)
            {
                continue;
            }

            var start = segment.Start;
            var end = start + segment.Received;
            if (end <= 0 || start >= durableLength)
            {
                continue;
            }

            if (start < 0)
            {
                start = 0;
            }

            if (end > durableLength)
            {
                end = durableLength;
            }

            claims.Add((start, end));
        }

        claims.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        long covered = 0;
        foreach (var claim in claims)
        {
            if (claim.Start > covered)
            {
                return -1;
            }

            if (claim.End > covered)
            {
                covered = claim.End;
            }
        }

        return covered;
    }

    private static bool ReservedOverlaps(Segment segment, long start, long end)
    {
        return segment.Start < end && segment.End >= start;
    }

    private static bool FileEndsInside(Segment segment, long durableLength)
    {
        if (segment.End == long.MaxValue)
        {
            return true;
        }

        return durableLength <= segment.End + 1;
    }

    private static long SpanLength(Segment segment)
    {
        if (segment.End == long.MaxValue && segment.Start <= 0)
        {
            return long.MaxValue;
        }

        return segment.End - segment.Start + 1;
    }

    private static long DurableLength(string tempFilePath)
    {
        if (!File.Exists(tempFilePath))
        {
            return 0;
        }

        return new FileInfo(tempFilePath).Length;
    }
}
