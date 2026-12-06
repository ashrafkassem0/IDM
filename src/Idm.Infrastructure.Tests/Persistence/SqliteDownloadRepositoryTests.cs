using System.Globalization;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class SqliteDownloadRepositoryTests : IDisposable
{
    private const string SentinelOwner = "fail-sentinel";

    private readonly string _directory;

    public SqliteDownloadRepositoryTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-downloads-" + Guid.NewGuid().ToString("N"));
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
    public void AddThenReopenReturnsJobAndBothSegments()
    {
        var path = DatabasePath();
        var modified = new DateTimeOffset(2026, 12, 3, 9, 15, 30, 123, TimeSpan.FromHours(2));
        var job = new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/archive.bin",
            @"D:\temp\archive.bin.part",
            @"D:\done\archive.bin",
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: 5_000_000_000,
            receivedBytes: 4_000_000_000,
            queueId: Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            attempts: 3,
            etag: "\"abc\"",
            lastModified: modified,
            categoryId: Guid.Parse("12121212-3434-5656-7878-909090909090"));
        var first = new Segment(job.Id, 0, 2_499_999_999, received: 3_000_000_000, SegmentState.Active, owner: null);
        var second = new Segment(job.Id, 2_500_000_000, 4_999_999_999, received: 1_000_000_000, SegmentState.Pending, owner: "worker-2");

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(job, [first, second]);
        }

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);

            Assert.Null(repository.GetById(Guid.Parse("00000000-0000-0000-0000-000000000001")));

            var stored = repository.GetById(job.Id);
            Assert.NotNull(stored);
            AssertJobEqual(job, stored.Value.Job);
            Assert.Equal(2, stored.Value.Segments.Count);
            AssertSegmentEqual(first, stored.Value.Segments[0]);
            AssertSegmentEqual(second, stored.Value.Segments[1]);
        }
    }

    [Fact]
    public void ListByStateReturnsOnlyMatchingJobs()
    {
        var path = DatabasePath();
        var downloading = new DownloadJob(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "https://example.com/one.bin",
            "one.part",
            "one.bin",
            DownloadProtocol.Http,
            DownloadState.Downloading);
        var paused = new DownloadJob(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "ftp://files.example/two.bin",
            "two.part",
            "two.bin",
            DownloadProtocol.Ftp,
            DownloadState.Paused,
            totalBytes: 10,
            receivedBytes: 0,
            queueId: null,
            attempts: 1,
            etag: null,
            lastModified: null);

        using var db = new IdmDb(path);
        IDownloadRepository repository = new SqliteDownloadRepository(db);
        repository.Add(paused, []);
        repository.Add(downloading, [new Segment(downloading.Id, 0, 9)]);

        var matches = repository.ListByState(DownloadState.Downloading);

        var match = Assert.Single(matches);
        Assert.Equal(downloading.Id, match.Id);
        Assert.Equal(DownloadState.Downloading, match.State);
        Assert.Equal(DownloadProtocol.Http, match.Protocol);
        Assert.Empty(repository.ListByState(DownloadState.Completed));

        var pausedMatch = Assert.Single(repository.ListByState(DownloadState.Paused));
        Assert.Equal(paused.Id, pausedMatch.Id);
        Assert.Null(pausedMatch.QueueId);
        Assert.Null(pausedMatch.CategoryId);
        Assert.Null(pausedMatch.ETag);
        Assert.Null(pausedMatch.LastModified);
        Assert.Equal(1, pausedMatch.Attempts);
    }

    [Fact]
    public void ListReturnsEveryJobOrderedById()
    {
        var path = DatabasePath();
        var later = new DownloadJob(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "https://example.com/two.bin",
            "two.part",
            "two.bin",
            DownloadProtocol.Https,
            DownloadState.Paused);
        var earlier = new DownloadJob(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "ftp://files.example/one.bin",
            "one.part",
            "one.bin",
            DownloadProtocol.Ftp,
            DownloadState.Created);

        using var db = new IdmDb(path);
        IDownloadRepository repository = new SqliteDownloadRepository(db);
        Assert.Empty(repository.List());

        repository.Add(later, []);
        repository.Add(earlier, [new Segment(earlier.Id, 0, 9)]);

        var jobs = repository.List();

        Assert.Equal(2, jobs.Count);
        Assert.Equal(earlier.Id, jobs[0].Id);
        Assert.Equal(DownloadState.Created, jobs[0].State);
        Assert.Equal(DownloadProtocol.Ftp, jobs[0].Protocol);
        Assert.Equal(later.Id, jobs[1].Id);
        Assert.Equal(DownloadState.Paused, jobs[1].State);
        Assert.Equal(DownloadProtocol.Https, jobs[1].Protocol);
    }

    [Fact]
    public void UpdateReplacesJobAndSegments()
    {
        var path = DatabasePath();
        var job = new DownloadJob(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "https://example.com/old.bin",
            "old.part",
            "old.bin",
            DownloadProtocol.Https,
            DownloadState.Paused,
            totalBytes: 100,
            receivedBytes: 10,
            queueId: Guid.Parse("44444444-4444-4444-4444-444444444444"),
            attempts: 2,
            etag: "\"old\"",
            lastModified: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var keptAside = new Segment(job.Id, 0, 49, received: 10, state: SegmentState.Complete, owner: "worker-a");
        var dropped = new Segment(job.Id, 50, 99, received: 0, state: SegmentState.Pending, owner: null);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(job, [keptAside, dropped]);

            job.Url = "https://example.com/new.bin";
            job.TempPath = "new.part";
            job.FinalPath = "new.bin";
            job.Protocol = DownloadProtocol.Http;
            job.State = DownloadState.Downloading;
            job.TotalBytes = 80;
            job.ReceivedBytes = 25;
            job.QueueId = null;
            job.Attempts = 4;
            job.ETag = null;
            job.LastModified = null;
            job.CategoryId = Guid.Parse("12121212-3434-5656-7878-909090909090");
            var replacement = new Segment(job.Id, 0, 79, received: 25, state: SegmentState.Active, owner: "worker-b");
            repository.Update(job, [replacement]);
        }

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var stored = repository.GetById(job.Id);
            Assert.NotNull(stored);
            AssertJobEqual(job, stored.Value.Job);
            var segment = Assert.Single(stored.Value.Segments);
            AssertSegmentEqual(new Segment(job.Id, 0, 79, 25, SegmentState.Active, "worker-b"), segment);
        }
    }

    [Fact]
    public void AddFailureInsideTransactionLeavesNoJobOrOrphanSegment()
    {
        var path = DatabasePath();
        var existing = new DownloadJob(
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            "https://example.com/kept.bin",
            "kept.part",
            "kept.bin",
            DownloadProtocol.Https,
            DownloadState.Queued,
            totalBytes: 20,
            receivedBytes: 5,
            attempts: 1,
            etag: "\"kept\"");
        var existingSegment = new Segment(existing.Id, 0, 19, received: 5, state: SegmentState.Active, owner: "worker-kept");
        var failed = new DownloadJob(
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
            "https://example.com/failed.bin",
            "failed.part",
            "failed.bin",
            DownloadProtocol.Ftp,
            DownloadState.Created,
            totalBytes: 30,
            receivedBytes: 1);
        var writtenBeforeFailure = new Segment(failed.Id, 0, 9, received: 1, state: SegmentState.Pending, owner: "worker-ok");
        var sentinel = new Segment(failed.Id, 10, 29, received: 0, state: SegmentState.Pending, owner: SentinelOwner);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(existing, [existingSegment]);
            InstallSentinelTrigger(db);

            var exception = Assert.Throws<SqliteException>(() => repository.Add(failed, [writtenBeforeFailure, sentinel]));
            Assert.Contains("sentinel owner", exception.Message, StringComparison.Ordinal);
        }

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            Assert.Null(repository.GetById(failed.Id));
            Assert.Equal(0, CountSegments(db, failed.Id));

            var stored = repository.GetById(existing.Id);
            Assert.NotNull(stored);
            AssertJobEqual(existing, stored.Value.Job);
            var segment = Assert.Single(stored.Value.Segments);
            AssertSegmentEqual(existingSegment, segment);
            Assert.Equal(0, CountOrphanSegments(db));
        }
    }

    [Fact]
    public void UpdateFailureInsideTransactionKeepsPreviousJobAndSegments()
    {
        var path = DatabasePath();
        var job = new DownloadJob(
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            "https://example.com/stable.bin",
            "stable.part",
            "stable.bin",
            DownloadProtocol.Https,
            DownloadState.Paused,
            totalBytes: 200,
            receivedBytes: 10,
            queueId: Guid.Parse("88888888-8888-8888-8888-888888888888"),
            attempts: 2,
            etag: "\"stable\"",
            lastModified: new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.FromHours(3)));
        var first = new Segment(job.Id, 0, 99, received: 10, state: SegmentState.Complete, owner: "worker-a");
        var second = new Segment(job.Id, 100, 199, received: 0, state: SegmentState.Pending, owner: null);

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(job, [first, second]);
            InstallSentinelTrigger(db);

            job.Url = "https://example.com/half-written.bin";
            job.State = DownloadState.Downloading;
            job.ReceivedBytes = 50;
            job.ETag = "\"new\"";
            var partial = new Segment(job.Id, 0, 10, received: 5, state: SegmentState.Active, owner: "worker-new");
            var sentinel = new Segment(job.Id, 11, 20, received: 0, state: SegmentState.Pending, owner: SentinelOwner);

            var exception = Assert.Throws<SqliteException>(() => repository.Update(job, [partial, sentinel]));
            Assert.Contains("sentinel owner", exception.Message, StringComparison.Ordinal);
        }

        job.Url = "https://example.com/stable.bin";
        job.State = DownloadState.Paused;
        job.ReceivedBytes = 10;
        job.ETag = "\"stable\"";

        using (var db = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var stored = repository.GetById(job.Id);
            Assert.NotNull(stored);
            AssertJobEqual(job, stored.Value.Job);
            Assert.Equal(2, stored.Value.Segments.Count);
            AssertSegmentEqual(first, stored.Value.Segments[0]);
            AssertSegmentEqual(second, stored.Value.Segments[1]);
            Assert.Equal(0, CountOrphanSegments(db));
            Assert.Equal(0, CountSegmentsWithOwner(db, SentinelOwner));
        }
    }

    [Fact]
    public void CategoryIsStoredAndDownloadsSchemaHasNoIconColumn()
    {
        var path = DatabasePath();
        var categoryId = Guid.Parse("13131313-1313-1313-1313-131313131313");
        var job = new DownloadJob(
            Guid.Parse("14141414-1414-1414-1414-141414141414"),
            "https://example.com/categorized.bin",
            "categorized.part",
            "categorized.bin",
            DownloadProtocol.Https,
            categoryId: categoryId);

        using var db = new IdmDb(path);
        using (var command = db.Connection.CreateCommand())
        {
            command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'Downloads';";
            var sql = Assert.IsType<string>(command.ExecuteScalar());
            Assert.Contains("CategoryId", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("icon", sql, StringComparison.OrdinalIgnoreCase);
        }

        using (var command = db.Connection.CreateCommand())
        {
            command.CommandText = "SELECT Version FROM SchemaVersion;";
            Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture));
        }

        IDownloadRepository repository = new SqliteDownloadRepository(db);
        repository.Add(job, []);

        var columns = ReadDownloadColumns(db);
        Assert.Contains("CategoryId", columns);
        Assert.DoesNotContain(columns, name => name.Contains("icon", StringComparison.OrdinalIgnoreCase));

        using (var icon = db.Connection.CreateCommand())
        {
            icon.CommandText = "SELECT Icon FROM Downloads LIMIT 1;";
            var missing = Assert.Throws<SqliteException>(() => icon.ExecuteScalar());
            Assert.Contains("Icon", missing.Message, StringComparison.OrdinalIgnoreCase);
        }

        var stored = repository.GetById(job.Id);
        Assert.NotNull(stored);
        Assert.Equal(categoryId, stored.Value.Job.CategoryId);
        Assert.Null(stored.Value.Job.QueueId);

        job.CategoryId = null;
        repository.Update(job, []);
        var cleared = repository.GetById(job.Id);
        Assert.NotNull(cleared);
        Assert.Null(cleared.Value.Job.CategoryId);
    }

    private string DatabasePath() => Path.Combine(_directory, "idm.sqlite");

    private static List<string> ReadDownloadColumns(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('Downloads') ORDER BY cid;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static void InstallSentinelTrigger(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText =
            """
            CREATE TEMP TRIGGER Segments_RejectSentinelOwner
            BEFORE INSERT ON Segments
            WHEN NEW.Owner = 'fail-sentinel'
            BEGIN
                SELECT RAISE(ABORT, 'sentinel owner');
            END;
            """;
        command.ExecuteNonQuery();
    }

    private static long CountOrphanSegments(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT COUNT(*)
            FROM Segments AS s
            LEFT JOIN Downloads AS d ON d.Id = s.DownloadId
            WHERE d.Id IS NULL;
            """;
        return ReadCount(command);
    }

    private static long CountSegments(IdmDb db, Guid downloadId)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Segments WHERE DownloadId = $id;";
        command.Parameters.Add("$id", SqliteType.Text).Value = downloadId.ToString("D", CultureInfo.InvariantCulture);
        return ReadCount(command);
    }

    private static long CountSegmentsWithOwner(IdmDb db, string owner)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Segments WHERE Owner = $owner;";
        command.Parameters.Add("$owner", SqliteType.Text).Value = owner;
        return ReadCount(command);
    }

    private static long ReadCount(SqliteCommand command)
        => Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);

    private static void AssertJobEqual(DownloadJob expected, DownloadJob actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.State, actual.State);
        Assert.Equal(expected.Url, actual.Url);
        Assert.Equal(expected.TempPath, actual.TempPath);
        Assert.Equal(expected.FinalPath, actual.FinalPath);
        Assert.Equal(expected.TotalBytes, actual.TotalBytes);
        Assert.Equal(expected.ReceivedBytes, actual.ReceivedBytes);
        Assert.Equal(expected.QueueId, actual.QueueId);
        Assert.Equal(expected.CategoryId, actual.CategoryId);
        Assert.Equal(expected.Attempts, actual.Attempts);
        Assert.Equal(expected.Protocol, actual.Protocol);
        Assert.Equal(expected.ETag, actual.ETag);
        Assert.Equal(expected.LastModified, actual.LastModified);
        Assert.Equal(expected.SecretRefId, actual.SecretRefId);
        Assert.Equal(expected.ScanResult, actual.ScanResult);
    }

    private static void AssertSegmentEqual(Segment expected, Segment actual)
    {
        Assert.Equal(expected.DownloadId, actual.DownloadId);
        Assert.Equal(expected.Start, actual.Start);
        Assert.Equal(expected.End, actual.End);
        Assert.Equal(expected.Received, actual.Received);
        Assert.Equal(expected.State, actual.State);
        Assert.Equal(expected.Owner, actual.Owner);
    }
}
