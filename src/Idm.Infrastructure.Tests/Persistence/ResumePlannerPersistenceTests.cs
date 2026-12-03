using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class ResumePlannerPersistenceTests : IDisposable
{
    private readonly string _directory;

    public ResumePlannerPersistenceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-resume-" + Guid.NewGuid().ToString("N"));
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
    public void PausedJobReloadedFromSqliteReturnsAResumePlan()
    {
        var path = DatabasePath("paused.sqlite");
        var job = new DownloadJob(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "https://example.com/movie.bin",
            @"D:\temp\movie.bin.part",
            @"D:\done\movie.bin",
            DownloadProtocol.Https,
            DownloadState.Paused,
            totalBytes: 300,
            receivedBytes: 120,
            queueId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
            attempts: 2,
            etag: "\"etag\"",
            lastModified: new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
        var finished = new Segment(job.Id, 0, 99, received: 100, state: SegmentState.Complete);
        var partial = new Segment(job.Id, 100, 199, received: 20, state: SegmentState.Active, owner: "worker-1");

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(job, [finished, partial]);
        }

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var stored = repository.GetById(job.Id);
            Assert.NotNull(stored);

            var plan = ResumePlanner.Plan(stored.Value.Job, stored.Value.Segments);

            Assert.NotNull(plan);
            Assert.Same(stored.Value.Job, plan.Job);
            Assert.Equal(job.Id, plan.Job.Id);
            Assert.Equal(DownloadState.Paused, plan.Job.State);
            Assert.Equal(DownloadTrigger.Resume, plan.Trigger);
            var candidate = Assert.Single(plan.CandidateSegments);
            Assert.Equal(100, candidate.Start);
            Assert.Equal(199, candidate.End);
            Assert.Equal(20, candidate.Received);
            Assert.Equal(SegmentState.Active, candidate.State);
            Assert.Equal("worker-1", candidate.Owner);
            Assert.Equal(DownloadState.Paused, stored.Value.Job.State);
        }
    }

    [Fact]
    public void CompletedJobDoesNotAppearInResumePlans()
    {
        var path = DatabasePath("completed.sqlite");
        var completed = new DownloadJob(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "https://example.com/done.bin",
            @"D:\temp\done.bin.part",
            @"D:\done\done.bin",
            DownloadProtocol.Https,
            DownloadState.Completed,
            totalBytes: 50,
            receivedBytes: 50,
            attempts: 1,
            etag: "\"done\"");
        var paused = new DownloadJob(
            Guid.Parse("44444444-4444-4444-4444-444444444444"),
            "ftp://files.example/open.bin",
            @"D:\temp\open.bin.part",
            @"D:\done\open.bin",
            DownloadProtocol.Ftp,
            DownloadState.Paused,
            totalBytes: 50,
            receivedBytes: 0);
        var completedSegment = new Segment(completed.Id, 0, 49, received: 10, state: SegmentState.Active);
        var pausedSegment = new Segment(paused.Id, 0, 49, received: 0, state: SegmentState.Pending);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(completed, [completedSegment]);
            repository.Add(paused, [pausedSegment]);
        }

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var completedStored = repository.GetById(completed.Id);
            var pausedStored = repository.GetById(paused.Id);
            Assert.NotNull(completedStored);
            Assert.NotNull(pausedStored);

            var plans = ResumePlanner.PlanAll([completedStored.Value, pausedStored.Value]);

            Assert.DoesNotContain(plans, plan => plan.Job.Id == completed.Id);
            var plan = Assert.Single(plans);
            Assert.Equal(paused.Id, plan.Job.Id);
            Assert.Equal(DownloadState.Paused, plan.Job.State);
            Assert.Equal(DownloadTrigger.Resume, plan.Trigger);
            Assert.Equal(DownloadState.Completed, completedStored.Value.Job.State);
            Assert.Equal(50, completedStored.Value.Job.ReceivedBytes);
        }
    }

    private string DatabasePath(string fileName) => Path.Combine(_directory, fileName);
}
