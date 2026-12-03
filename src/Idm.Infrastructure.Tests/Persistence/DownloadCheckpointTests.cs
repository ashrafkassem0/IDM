using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class DownloadCheckpointTests : IDisposable
{
    private readonly string _directory;

    public DownloadCheckpointTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-checkpoint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task FailedFlushDoesNotStoreNewReceivedBytes()
    {
        var path = Path.Combine(_directory, "idm.sqlite");
        var id = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var seeded = new DownloadJob(
            id,
            "https://example.com/file.bin",
            "file.part",
            "file.bin",
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: 1_000,
            receivedBytes: 0);
        var seededSegment = new Segment(id, 0, 999);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(seeded, [seededSegment]);
        }

        var progressed = new DownloadJob(
            id,
            seeded.Url,
            seeded.TempPath,
            seeded.FinalPath,
            seeded.Protocol,
            seeded.State,
            seeded.TotalBytes,
            receivedBytes: 100);
        var progressedSegment = new Segment(id, 0, 999, received: 100, state: SegmentState.Active);

        var exception = await Assert.ThrowsAsync<IOException>(async () =>
        {
            using var db = new IdmDb(path);
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var checkpoint = new DownloadCheckpoint(new ThrowingFileCheckpoint(), repository);
            await checkpoint.SaveAsync(progressed, [progressedSegment], CancellationToken.None);
        });
        Assert.Equal("Temp file flush failed.", exception.Message);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var stored = repository.GetById(id);
            Assert.NotNull(stored);
            Assert.Equal(0, stored.Value.Job.ReceivedBytes);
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
}
