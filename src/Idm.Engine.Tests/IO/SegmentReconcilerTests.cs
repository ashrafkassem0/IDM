using Idm.Domain.Downloads;
using Idm.Engine.IO;
using Xunit;

namespace Idm.Engine.Tests.IO;

public class SegmentReconcilerTests
{
    [Fact]
    public async Task ClaimedReceivedIsClippedToTheFileLength()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 600);
            var job = CreateJob(totalBytes: 1_000, receivedBytes: 1_000);
            var segment = new Segment(job.Id, 0, 999, received: 1_000, state: SegmentState.Active);
            DownloadJob? savedJob = null;
            IReadOnlyList<Segment>? savedSegments = null;
            var saves = 0;
            var reconciler = new SegmentReconciler((candidate, segments, _) =>
            {
                saves++;
                savedJob = candidate;
                savedSegments = segments;
                return Task.CompletedTask;
            });

            await reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None);

            Assert.Equal(600, segment.Received);
            Assert.Equal(600, segment.Start + segment.Received);
            Assert.Equal(SegmentState.Active, segment.State);
            Assert.Equal(600, job.ReceivedBytes);
            Assert.Equal(1, saves);
            Assert.Same(job, savedJob);
            Assert.NotNull(savedSegments);
            var saved = Assert.Single(savedSegments);
            Assert.Same(segment, saved);
            Assert.Equal(600, saved.Received);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LongerFileDoesNotRaiseReceived()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 900);
            var job = CreateJob(totalBytes: 1_000, receivedBytes: 400);
            var first = new Segment(job.Id, 0, 499, received: 400, state: SegmentState.Active);
            var second = new Segment(job.Id, 500, 999, received: 0, state: SegmentState.Pending);
            var reconciler = new SegmentReconciler((_, _, _) => Task.CompletedTask);

            await reconciler.ReconcileAsync(job, [first, second], path, CancellationToken.None);

            Assert.Equal(400, first.Received);
            Assert.Equal(0, second.Received);
            Assert.Equal(400, job.ReceivedBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task PreallocatedFileDoesNotRaiseReceived()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 1_000);
            var job = CreateJob(totalBytes: 1_000, receivedBytes: 400);
            var segment = new Segment(job.Id, 0, 999, received: 400, state: SegmentState.Active);
            var reconciler = new SegmentReconciler((_, _, _) => Task.CompletedTask);

            await reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None);

            Assert.Equal(400, segment.Received);
            Assert.Equal(400, job.ReceivedBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExtraBytesInsideOneSegmentRaiseReceived()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 700);
            var job = CreateJob(totalBytes: 1_000, receivedBytes: 400);
            var segment = new Segment(job.Id, 0, 999, received: 400, state: SegmentState.Active);
            var reconciler = new SegmentReconciler((_, _, _) => Task.CompletedTask);

            await reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None);

            Assert.Equal(700, segment.Received);
            Assert.Equal(700, segment.Start + segment.Received);
            Assert.Equal(700, job.ReceivedBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task EachSegmentIsClippedWhenItExtendsPastTheFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 600);
            var job = CreateJob(totalBytes: 2_000, receivedBytes: 910);
            var inside = new Segment(job.Id, 0, 399, received: 400, state: SegmentState.Complete);
            var overlap = new Segment(job.Id, 400, 1_999, received: 500, state: SegmentState.Active);
            var beyond = new Segment(job.Id, 2_000, 2_099, received: 10, state: SegmentState.Active);
            var reconciler = new SegmentReconciler((_, _, _) => Task.CompletedTask);

            await reconciler.ReconcileAsync(job, [inside, overlap, beyond], path, CancellationToken.None);

            Assert.Equal(400, inside.Received);
            Assert.Equal(200, overlap.Received);
            Assert.Equal(600, overlap.Start + overlap.Received);
            Assert.Equal(0, beyond.Received);
            Assert.Equal(600, job.ReceivedBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task MissingTempFileClipsReceivedToZero()
    {
        var path = Path.Combine(Path.GetTempPath(), "idm-reconcile-missing-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.False(File.Exists(path));
            var job = CreateJob(totalBytes: 1_000, receivedBytes: 1_000);
            var segment = new Segment(job.Id, 0, 999, received: 1_000, state: SegmentState.Active);
            IReadOnlyList<Segment>? savedSegments = null;
            var reconciler = new SegmentReconciler((_, segments, _) =>
            {
                savedSegments = segments;
                return Task.CompletedTask;
            });

            await reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None);

            Assert.Equal(0, segment.Received);
            Assert.Equal(0, job.ReceivedBytes);
            Assert.NotNull(savedSegments);
            Assert.Equal(0, Assert.Single(savedSegments).Received);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void SetLength(string path, long length)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        stream.SetLength(length);
    }

    private static DownloadJob CreateJob(long totalBytes, long receivedBytes)
    {
        return new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/archive.bin",
            @"D:\temp\archive.bin.part",
            @"D:\done\archive.bin",
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: totalBytes,
            receivedBytes: receivedBytes);
    }
}
