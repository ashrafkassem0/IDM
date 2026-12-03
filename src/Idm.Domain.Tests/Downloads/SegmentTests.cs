using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Domain.Tests.Downloads;

public class SegmentTests
{
    [Fact]
    public void SegmentStoresItsJobRangeAndOwner()
    {
        var downloadId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

        var segment = new Segment(downloadId, start: 0, end: 99, received: 10, state: SegmentState.Active, owner: "worker-1");

        Assert.Equal(downloadId, segment.DownloadId);
        Assert.Equal(0, segment.Start);
        Assert.Equal(99, segment.End);
        Assert.Equal(new ByteRange(0, 99), segment.Range);
        Assert.Equal(10, segment.Received);
        Assert.Equal(SegmentState.Active, segment.State);
        Assert.Equal("worker-1", segment.Owner);
    }

    [Fact]
    public void SegmentDefaultsToPendingWithoutAnOwner()
    {
        var segment = new Segment(Guid.NewGuid(), start: 5, end: 5);

        Assert.Equal(SegmentState.Pending, segment.State);
        Assert.Equal(0, segment.Received);
        Assert.Null(segment.Owner);
        Assert.Equal(segment.Start, segment.End);
    }

    [Fact]
    public void SegmentRejectsAnInvertedRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Segment(Guid.NewGuid(), start: 4, end: 3));
    }
}
