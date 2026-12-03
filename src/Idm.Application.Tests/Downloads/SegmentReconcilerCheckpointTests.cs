using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Engine.IO;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public class SegmentReconcilerCheckpointTests
{
    [Fact]
    public async Task ReconcileSavesClippedSegmentsAfterFlush()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 600);
            var order = new List<string>();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var repository = new RecordingRepository(order, storedReceived: 1_000);
            var checkpoint = new DownloadCheckpoint(new OrderedFileCheckpoint(order, release.Task), repository);
            var reconciler = new SegmentReconciler(checkpoint.SaveAsync);
            var job = CreateJob(receivedBytes: 1_000);
            var segment = new Segment(job.Id, 0, 999, received: 1_000, state: SegmentState.Active);

            var saving = reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None);
            try
            {
                release.TrySetResult();
                await saving.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                release.TrySetResult();
            }

            Assert.Equal(["flush", "repository"], order);
            Assert.Equal(1, repository.UpdateCalls);
            Assert.Equal(600, segment.Received);
            Assert.Equal(600, segment.Start + segment.Received);
            Assert.Equal(600, job.ReceivedBytes);
            Assert.Same(job, repository.UpdatedJob);
            Assert.NotNull(repository.UpdatedSegments);
            var saved = Assert.Single(repository.UpdatedSegments);
            Assert.Same(segment, saved);
            Assert.Equal(600, saved.Received);
            Assert.Equal(600, repository.StoredReceived);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FailedFlushDoesNotUpdateReceived()
    {
        var path = Path.GetTempFileName();
        try
        {
            SetLength(path, 600);
            var order = new List<string>();
            var repository = new RecordingRepository(order, storedReceived: 1_000);
            var checkpoint = new DownloadCheckpoint(new ThrowingFileCheckpoint(), repository);
            var reconciler = new SegmentReconciler(checkpoint.SaveAsync);
            var job = CreateJob(receivedBytes: 1_000);
            var segment = new Segment(job.Id, 0, 999, received: 1_000, state: SegmentState.Active);

            var exception = await Assert.ThrowsAsync<IOException>(() =>
                reconciler.ReconcileAsync(job, [segment], path, CancellationToken.None));

            Assert.Equal("Temp file flush failed.", exception.Message);
            Assert.Empty(order);
            Assert.Equal(0, repository.UpdateCalls);
            Assert.Null(repository.UpdatedJob);
            Assert.Null(repository.UpdatedSegments);
            Assert.Equal(1_000, repository.StoredReceived);
            Assert.Equal(1_000, segment.Received);
            Assert.Equal(1_000, job.ReceivedBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void SetLength(string path, long length)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        stream.SetLength(length);
    }

    private static DownloadJob CreateJob(long receivedBytes)
    {
        return new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/archive.bin",
            @"D:\temp\archive.bin.part",
            @"D:\done\archive.bin",
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: 1_000,
            receivedBytes: receivedBytes);
    }

    /// <summary>
    /// Records "flush" only after <see cref="FlushAsync"/> is released, so a repository
    /// call that runs before the flush finishes is ordered first.
    /// </summary>
    private sealed class OrderedFileCheckpoint : IFileCheckpoint
    {
        private readonly List<string> _order;
        private readonly Task _release;

        public OrderedFileCheckpoint(List<string> order, Task release)
        {
            _order = order;
            _release = release;
        }

        public async Task FlushAsync(DownloadJob job, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(job);
            cancellationToken.ThrowIfCancellationRequested();
            await _release.ConfigureAwait(false);
            _order.Add("flush");
        }
    }

    private sealed class ThrowingFileCheckpoint : IFileCheckpoint
    {
        public Task FlushAsync(DownloadJob job, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(job);
            cancellationToken.ThrowIfCancellationRequested();
            throw new IOException("Temp file flush failed.");
        }
    }

    private sealed class RecordingRepository : IDownloadRepository
    {
        private readonly List<string> _order;

        public RecordingRepository(List<string> order, long storedReceived)
        {
            _order = order;
            StoredReceived = storedReceived;
        }

        public long StoredReceived { get; private set; }

        public int UpdateCalls { get; private set; }

        public DownloadJob? UpdatedJob { get; private set; }

        public IReadOnlyList<Segment>? UpdatedSegments { get; private set; }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _order.Add("add");
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            UpdateCalls++;
            UpdatedJob = job;
            UpdatedSegments = segments;
            StoredReceived = job.ReceivedBytes;
            _order.Add("repository");
        }

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List()
            => throw new NotSupportedException();

        public void Remove(Guid id) => throw new NotSupportedException();
    }
}
