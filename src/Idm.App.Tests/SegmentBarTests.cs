using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Idm.App.Controls;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public class SegmentBarTests
{
    [Fact]
    public void ThreeKnownSegmentsShareWidthByInclusiveLength()
    {
        var id = Guid.NewGuid();
        var segments = new Segment[]
        {
            new(id, start: 0, end: 99, received: 0, state: SegmentState.Pending),
            new(id, start: 100, end: 299, received: 50, state: SegmentState.Active, owner: "worker-1"),
            new(id, start: 300, end: 599, received: 300, state: SegmentState.Complete, owner: "worker-2"),
        };

        var widths = SegmentBarLayout.Widths(segments, 600);

        Assert.Equal(3, widths.Count);
        Assert.Equal(100d, widths[0]);
        Assert.Equal(200d, widths[1]);
        Assert.Equal(300d, widths[2]);
        Assert.Equal(600d, widths[0] + widths[1] + widths[2]);
    }

    [Fact]
    public void InclusiveEndCountsAsAByte()
    {
        var segment = new Segment(Guid.NewGuid(), start: 5, end: 5);

        var widths = SegmentBarLayout.Widths([segment], 40);

        Assert.Equal(40d, Assert.Single(widths));
        Assert.Equal(1, SegmentBarLayout.InclusiveLength(segment));
    }

    [Fact]
    public void SnapshotKeepsValuesAfterTheSourceChanges()
    {
        var id = Guid.NewGuid();
        var live = new Segment(id, start: 0, end: 99, received: 4, state: SegmentState.Active, owner: "worker-1");
        var source = new List<Segment> { live };

        var snapshot = SegmentBarLayout.Snapshot(source);
        live.Received = 80;
        live.State = SegmentState.Failed;
        live.Owner = "other";
        source.Clear();

        var copy = Assert.Single(snapshot);
        Assert.NotSame(live, copy);
        Assert.Equal(4, copy.Received);
        Assert.Equal(0, copy.Start);
        Assert.Equal(99, copy.End);
        Assert.Equal(SegmentState.Active, copy.State);
        Assert.Equal("worker-1", copy.Owner);
        Assert.Empty(source);
    }

    [Fact]
    public void UpdateCopiesSegmentsBeforePostingToTheDispatcher()
    {
        RunOnSta(PostSnapshotFromWorker);
    }

    private static void PostSnapshotFromWorker()
    {
        var bar = new SegmentBar();
        var live = new Segment(Guid.NewGuid(), start: 0, end: 99, received: 5, state: SegmentState.Active);
        var source = new List<Segment> { live };

        var worker = new Thread(() =>
        {
            bar.Update(source);
            live.Received = 99;
            source.Clear();
        });
        worker.IsBackground = true;
        worker.Start();
        if (!worker.Join(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("The segment update did not return. The worker must post a copy to the dispatcher.");
        }

        Assert.Empty(bar.Segments);
        PumpDispatcher();

        var shown = Assert.Single(bar.Segments);
        Assert.NotSame(live, shown);
        Assert.Equal(5, shown.Received);
        Assert.Equal(0, shown.Start);
        Assert.Equal(99, shown.End);
        Assert.Equal(99, live.Received);
        Assert.Empty(source);
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(
            () => frame.Continue = false,
            DispatcherPriority.Background);
        Dispatcher.PushFrame(frame);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
