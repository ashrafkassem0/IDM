using Idm.Domain.Downloads;

namespace Idm.Engine.Segmentation;

/// <summary>
/// Splits the largest unfinished span, or hands the following unstarted span to the connection that just finished.
/// Inclusive length is <c>End - Start + 1</c>. Remaining bytes are that length minus <see cref="Segment.Received"/>.
/// The planner does not open a socket, a file, or a database.
/// </summary>
public static class SegmentPlanner
{
    /// <summary>
    /// Smallest remaining inclusive length that may be split. One mebibyte.
    /// A shorter remainder stays on its current segment.
    /// </summary>
    public const long MinimumSplitBytes = 1024L * 1024L;

    /// <summary>
    /// Splits the incomplete segment with the largest remainder into two inclusive halves.
    /// The current segment keeps its start, received bytes, state, and owner, and its end moves
    /// to the midpoint of the unfinished tail. The far half is a new <see cref="SegmentState.Pending"/>
    /// segment with nothing received and no owner.
    /// When the largest remainder is below <paramref name="threshold"/>, or no unfinished segment remains,
    /// the same list is returned and no segment is added.
    /// </summary>
    /// <param name="threshold">
    /// Minimum remaining bytes required to split. Omit it to use <see cref="MinimumSplitBytes"/>.
    /// A remainder equal to the threshold is split. A smaller remainder is not.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="segments"/> is null, or one of its entries is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="threshold"/> is less than one.
    /// </exception>
    public static IReadOnlyList<Segment> SplitLargest(
        IReadOnlyList<Segment> segments,
        long threshold = MinimumSplitBytes)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (threshold < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(threshold),
                threshold,
                "Threshold must be at least one byte.");
        }

        var chosenIndex = -1;
        var chosenRemaining = 0L;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            ArgumentNullException.ThrowIfNull(segment);
            var remaining = Remaining(segment);
            if (remaining > chosenRemaining)
            {
                chosenIndex = index;
                chosenRemaining = remaining;
            }
        }

        if (chosenIndex < 0 || chosenRemaining < threshold || chosenRemaining < 2)
        {
            return segments;
        }

        var chosen = segments[chosenIndex];
        var originalEnd = chosen.End;
        var resumeAt = chosen.Start + chosen.Received;
        var newEnd = resumeAt + ((originalEnd - resumeAt) / 2);
        chosen.Range = new ByteRange(chosen.Start, newEnd);

        var far = new Segment(
            chosen.DownloadId,
            newEnd + 1,
            originalEnd,
            received: 0,
            state: SegmentState.Pending,
            owner: null);

        var plan = new List<Segment>(segments.Count + 1);
        for (var index = 0; index < segments.Count; index++)
        {
            plan.Add(segments[index]);
            if (index == chosenIndex)
            {
                plan.Add(far);
            }
        }

        return plan;
    }

    /// <summary>
    /// Assigns the segment that follows <paramref name="finishedSegment"/> to the same owner
    /// when that follower has not started: <see cref="SegmentState.Pending"/>, nothing received, and no owner.
    /// The follower keeps its inclusive range. No segment is created.
    /// When there is no such follower, the same list is returned unchanged.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="segments"/> or <paramref name="finishedSegment"/> is null, or a list entry is null.
    /// </exception>
    public static IReadOnlyList<Segment> Reassign(
        IReadOnlyList<Segment> segments,
        Segment finishedSegment)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(finishedSegment);

        var finishedIndex = -1;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            ArgumentNullException.ThrowIfNull(segment);
            if (ReferenceEquals(segment, finishedSegment))
            {
                finishedIndex = index;
                break;
            }
        }

        if (finishedIndex < 0 || finishedIndex + 1 >= segments.Count)
        {
            return segments;
        }

        var next = segments[finishedIndex + 1];
        if (IsUnstarted(next))
        {
            next.Owner = finishedSegment.Owner;
        }

        return segments;
    }

    /// <summary>
    /// Bytes still inside an unfinished span. A complete span, and a span with nothing left, contribute 0.
    /// </summary>
    private static long Remaining(Segment segment)
    {
        if (segment.State == SegmentState.Complete)
        {
            return 0;
        }

        var length = segment.End - segment.Start + 1;
        if (segment.Received < 0 || segment.Received >= length)
        {
            return 0;
        }

        return length - segment.Received;
    }

    private static bool IsUnstarted(Segment segment)
    {
        return segment.State == SegmentState.Pending
            && segment.Received == 0
            && string.IsNullOrEmpty(segment.Owner);
    }
}
