using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public class DownloadCheckpointTests
{
    [Fact]
    public async Task SaveAsyncFlushesThenUpdatesRepository()
    {
        var order = new List<string>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = new OrderedFileCheckpoint(order, release.Task);
        var repository = new OrderedRepository(order);
        var checkpoint = new DownloadCheckpoint(files, repository);
        var job = CreateJob(receivedBytes: 40);
        IReadOnlyList<Segment> segments = [new Segment(job.Id, 0, 999, received: 40, state: SegmentState.Active)];

        var saving = checkpoint.SaveAsync(job, segments, CancellationToken.None);
        try
        {
            release.TrySetResult();
            await saving.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            release.TrySetResult();
        }

        // "flush" is recorded when FlushAsync finishes, so repository-then-flush fails here.
        Assert.Equal(["flush", "repository"], order);
        Assert.Equal(0, repository.AddCalls);
        Assert.Equal(1, repository.UpdateCalls);
        Assert.Same(job, repository.UpdatedJob);
        Assert.Same(segments, repository.UpdatedSegments);
    }

    [Fact]
    public async Task SaveAsyncDoesNotUpdateRepositoryWhenFlushThrows()
    {
        var order = new List<string>();
        var repository = new OrderedRepository(order);
        var checkpoint = new DownloadCheckpoint(new ThrowingFileCheckpoint(), repository);
        var job = CreateJob(receivedBytes: 100);
        IReadOnlyList<Segment> segments = [new Segment(job.Id, 0, 999, received: 100)];

        var exception = await Assert.ThrowsAsync<IOException>(() =>
            checkpoint.SaveAsync(job, segments, CancellationToken.None));

        Assert.Equal("Temp file flush failed.", exception.Message);
        Assert.Empty(order);
        Assert.Equal(0, repository.AddCalls);
        Assert.Equal(0, repository.UpdateCalls);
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

    private sealed class OrderedRepository : IDownloadRepository
    {
        private readonly List<string> _order;

        public OrderedRepository(List<string> order) => _order = order;

        public int AddCalls { get; private set; }

        public int UpdateCalls { get; private set; }

        public DownloadJob? UpdatedJob { get; private set; }

        public IReadOnlyList<Segment>? UpdatedSegments { get; private set; }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            AddCalls++;
            _order.Add("add");
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            UpdateCalls++;
            UpdatedJob = job;
            UpdatedSegments = segments;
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
