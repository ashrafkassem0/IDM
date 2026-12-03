using Idm.Domain.Downloads;
using Idm.Engine.Segmentation;
using Xunit;

namespace Idm.Engine.Tests.Segmentation;

public class SegmentPlannerTests
{
    [Fact]
    public void LargeIncompleteSegmentAndANewConnectionProduceTwoHalves()
    {
        var downloadId = Guid.NewGuid();
        var segment = new Segment(
            downloadId,
            start: 0,
            end: 199,
            received: 40,
            state: SegmentState.Active,
            owner: "conn-1");
        IReadOnlyList<Segment> segments = [segment];

        var plan = SegmentPlanner.SplitLargest(segments, threshold: 16);

        Assert.Equal(2, plan.Count);
        var near = plan[0];
        var far = plan[1];
        Assert.Same(segment, near);
        Assert.Equal(0, near.Start);
        Assert.Equal(119, near.End);
        Assert.Equal(40, near.Received);
        Assert.Equal(SegmentState.Active, near.State);
        Assert.Equal("conn-1", near.Owner);

        Assert.NotSame(segment, far);
        Assert.Equal(downloadId, far.DownloadId);
        Assert.Equal(120, far.Start);
        Assert.Equal(199, far.End);
        Assert.Equal(0, far.Received);
        Assert.Equal(SegmentState.Pending, far.State);
        Assert.Null(far.Owner);

        Assert.Equal(near.End + 1, far.Start);
        Assert.Equal(200, InclusiveLength(near) + InclusiveLength(far));
        Assert.Equal(80, InclusiveLength(near) - near.Received);
        Assert.Equal(80, InclusiveLength(far));
    }

    [Fact]
    public void RemainingBelowTheThresholdIsNotSplit()
    {
        var downloadId = Guid.NewGuid();
        const long end = 1_000_000;
        const long remaining = 32;
        var received = (end + 1) - remaining;
        var segment = new Segment(
            downloadId,
            start: 0,
            end: end,
            received: received,
            state: SegmentState.Active,
            owner: "conn-1");
        IReadOnlyList<Segment> segments = [segment];

        var plan = SegmentPlanner.SplitLargest(segments, threshold: remaining + 1);

        Assert.Same(segments, plan);
        var only = Assert.Single(plan);
        Assert.Same(segment, only);
        Assert.Equal(0, only.Start);
        Assert.Equal(end, only.End);
        Assert.Equal(received, only.Received);
        Assert.Equal(SegmentState.Active, only.State);
        Assert.Equal("conn-1", only.Owner);
    }

    [Fact]
    public void ReassignDoesNotCreateAThirdSegmentAndKeepsTheNextRange()
    {
        var downloadId = Guid.NewGuid();
        var finished = new Segment(
            downloadId,
            start: 0,
            end: 99,
            received: 100,
            state: SegmentState.Complete,
            owner: "conn-1");
        var nextStart = 100L;
        var nextEnd = nextStart + SegmentPlanner.MinimumSplitBytes - 1;
        var next = new Segment(
            downloadId,
            start: nextStart,
            end: nextEnd,
            received: 0,
            state: SegmentState.Pending,
            owner: null);
        IReadOnlyList<Segment> segments = [finished, next];

        var plan = SegmentPlanner.Reassign(segments, finished);

        Assert.Same(segments, plan);
        Assert.Equal(2, plan.Count);
        Assert.Same(finished, plan[0]);
        Assert.Same(next, plan[1]);
        Assert.Equal("conn-1", next.Owner);
        Assert.Equal(nextStart, next.Start);
        Assert.Equal(nextEnd, next.End);
        Assert.Equal(0, next.Received);
        Assert.Equal(SegmentState.Pending, next.State);
        Assert.Equal(0, finished.Start);
        Assert.Equal(99, finished.End);
        Assert.Equal(SegmentState.Complete, finished.State);
        Assert.Equal("conn-1", finished.Owner);
    }

    private static long InclusiveLength(Segment segment)
    {
        return segment.End - segment.Start + 1;
    }
}
