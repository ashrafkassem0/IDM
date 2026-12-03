using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public class DownloadFinalizerTests
{
    [Fact]
    public void OneByteGapDoesNotMoveTheFileOrDeleteSegments()
    {
        var root = Directory.CreateTempSubdirectory("idm-finalizer-");
        try
        {
            var tempPath = Path.Combine(root.FullName, "temp", "partial.bin");
            var finalPath = Path.Combine(root.FullName, "category", "partial.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            var original = new byte[] { 10, 20, 30, 40, 50 };
            File.WriteAllBytes(tempPath, original);

            var queueId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
            var job = CreateJob(tempPath, finalPath, totalBytes: original.Length, queueId);
            // Bytes 0 through 2, then 4. Byte 3 is the hole. The last end still matches the known size.
            IReadOnlyList<Segment> segments =
            [
                new Segment(job.Id, 0, 2, received: 3, state: SegmentState.Complete),
                new Segment(job.Id, 4, 4, received: 1, state: SegmentState.Complete),
            ];
            var repository = new FakeDownloadRepository();
            repository.Seed(job, segments);
            var events = CreateEvents();
            var finalizer = new DownloadFinalizer(repository, events);

            AssertLeftInPlace(finalizer, events, repository, job, segments, tempPath, finalPath, original, queueId);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void CoveredEndShortOfTheTotalDoesNotMoveTheFileOrDeleteSegments()
    {
        var root = Directory.CreateTempSubdirectory("idm-finalizer-");
        try
        {
            var tempPath = Path.Combine(root.FullName, "temp", "short.bin");
            var finalPath = Path.Combine(root.FullName, "category", "short.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            var original = new byte[] { 1, 2, 3, 4, 5 };
            File.WriteAllBytes(tempPath, original);

            var queueId = Guid.Parse("bbbbbbbb-bbbb-cccc-dddd-eeeeeeeeeeee");
            var job = CreateJob(tempPath, finalPath, totalBytes: original.Length, queueId);
            IReadOnlyList<Segment> segments =
            [
                new Segment(job.Id, 0, 3, received: 4, state: SegmentState.Complete),
            ];
            var repository = new FakeDownloadRepository();
            repository.Seed(job, segments);
            var events = CreateEvents();
            var finalizer = new DownloadFinalizer(repository, events);

            AssertLeftInPlace(finalizer, events, repository, job, segments, tempPath, finalPath, original, queueId);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void ExistingNameKeepsTheOriginalAndWritesASecondFile()
    {
        var root = Directory.CreateTempSubdirectory("idm-finalizer-");
        try
        {
            var category = Path.Combine(root.FullName, "category");
            Directory.CreateDirectory(category);
            var finalPath = Path.Combine(category, "index.html");
            var secondPath = Path.Combine(category, "index_2.html");
            var tempPath = Path.Combine(root.FullName, "temp", "index.html.part");
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

            var original = new byte[] { 9, 8, 7, 6 };
            var moved = new byte[] { 1, 2, 3, 4 };
            File.WriteAllBytes(finalPath, original);
            File.WriteAllBytes(tempPath, moved);

            var queueId = Guid.Parse("cccccccc-bbbb-cccc-dddd-eeeeeeeeeeee");
            var job = CreateJob(tempPath, finalPath, totalBytes: moved.Length, queueId);
            IReadOnlyList<Segment> segments =
            [
                new Segment(job.Id, 0, moved.Length - 1, received: moved.Length, state: SegmentState.Complete),
            ];
            var repository = new FakeDownloadRepository();
            repository.Seed(job, segments);
            var raised = new List<(Guid Id, string Path)>();
            var events = CreateEvents();
            var finalizer = new DownloadFinalizer(repository, events);
            events.DownloadCompleted += (_, args) => raised.Add((args.JobId, args.FinalPath));

            var destination = finalizer.Finalize(job, segments);

            Assert.Equal(secondPath, destination);
            Assert.Equal(original, File.ReadAllBytes(finalPath));
            Assert.Equal(moved, File.ReadAllBytes(secondPath));
            Assert.False(File.Exists(tempPath));
            Assert.False(File.Exists(Path.Combine(category, "index_3.html")));
            Assert.Equal(DownloadState.Completed, job.State);
            Assert.Null(job.QueueId);
            Assert.Equal(secondPath, job.FinalPath);
            var completed = Assert.Single(raised);
            Assert.Equal(job.Id, completed.Id);
            Assert.Equal(secondPath, completed.Path);
            AssertSegmentsCleared(repository, job.Id);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void SecondSuffixIsSkippedWhenThatNameAlsoExists()
    {
        var root = Directory.CreateTempSubdirectory("idm-finalizer-");
        try
        {
            var category = Path.Combine(root.FullName, "category");
            Directory.CreateDirectory(category);
            var finalPath = Path.Combine(category, "index.html");
            var secondPath = Path.Combine(category, "index_2.html");
            var thirdPath = Path.Combine(category, "index_3.html");
            var tempPath = Path.Combine(root.FullName, "temp", "index.html.part");
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

            var original = new byte[] { 1 };
            var second = new byte[] { 2, 2 };
            var moved = new byte[] { 3, 3, 3 };
            File.WriteAllBytes(finalPath, original);
            File.WriteAllBytes(secondPath, second);
            File.WriteAllBytes(tempPath, moved);

            var job = CreateJob(tempPath, finalPath, totalBytes: moved.Length, Guid.NewGuid());
            IReadOnlyList<Segment> segments =
            [
                new Segment(job.Id, 0, moved.Length - 1, received: moved.Length, state: SegmentState.Complete),
            ];
            var repository = new FakeDownloadRepository();
            repository.Seed(job, segments);
            var finalizer = new DownloadFinalizer(repository, CreateEvents());

            var destination = finalizer.Finalize(job, segments);

            Assert.Equal(thirdPath, destination);
            Assert.Equal(original, File.ReadAllBytes(finalPath));
            Assert.Equal(second, File.ReadAllBytes(secondPath));
            Assert.Equal(moved, File.ReadAllBytes(thirdPath));
            Assert.False(File.Exists(tempPath));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void FullCoverageMovesTheFileAndRaisesDownloadCompleted()
    {
        var root = Directory.CreateTempSubdirectory("idm-finalizer-");
        try
        {
            var category = Path.Combine(root.FullName, "category");
            var tempPath = Path.Combine(root.FullName, "temp", "report.pdf.part");
            var finalPath = Path.Combine(category, "report.pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);

            var payload = new byte[] { 4, 5, 6, 7, 8, 9 };
            File.WriteAllBytes(tempPath, payload);

            var queueId = Guid.Parse("dddddddd-bbbb-cccc-dddd-eeeeeeeeeeee");
            var job = CreateJob(tempPath, finalPath, totalBytes: payload.Length, queueId);
            IReadOnlyList<Segment> segments =
            [
                new Segment(job.Id, 4, 5, received: 2, state: SegmentState.Complete),
                new Segment(job.Id, 0, 3, received: 4, state: SegmentState.Complete),
            ];
            var repository = new FakeDownloadRepository();
            repository.Seed(job, segments);
            var raised = new List<(Guid Id, string Path)>();
            var events = CreateEvents();
            var finalizer = new DownloadFinalizer(repository, events);
            events.DownloadCompleted += (_, args) => raised.Add((args.JobId, args.FinalPath));

            var destination = finalizer.Finalize(job, segments);

            Assert.Equal(finalPath, destination);
            Assert.Equal(payload, File.ReadAllBytes(finalPath));
            Assert.False(File.Exists(tempPath));
            Assert.Equal(DownloadState.Completed, job.State);
            Assert.Null(job.QueueId);
            Assert.Equal(finalPath, job.FinalPath);
            var completed = Assert.Single(raised);
            Assert.Equal(job.Id, completed.Id);
            Assert.Equal(finalPath, completed.Path);
            AssertSegmentsCleared(repository, job.Id);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static DownloadEvents CreateEvents()
    {
        return new DownloadEvents(new IgnoringEventLogger());
    }

    private static void AssertLeftInPlace(
        DownloadFinalizer finalizer,
        DownloadEvents events,
        FakeDownloadRepository repository,
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        string tempPath,
        string finalPath,
        byte[] original,
        Guid queueId)
    {
        var raised = 0;
        events.DownloadCompleted += (_, _) => raised++;

        var destination = finalizer.Finalize(job, segments);

        Assert.Null(destination);
        Assert.Equal(0, raised);
        Assert.Equal(original, File.ReadAllBytes(tempPath));
        Assert.False(File.Exists(finalPath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(finalPath)));
        Assert.Equal(DownloadState.Downloading, job.State);
        Assert.Equal(queueId, job.QueueId);
        Assert.Equal(finalPath, job.FinalPath);
        Assert.Equal(0, repository.UpdateCalls);
        var stored = repository.GetById(job.Id);
        Assert.NotNull(stored);
        Assert.Equal(segments.Count, stored.Value.Segments.Count);
        Assert.Equal(segments[0].Start, stored.Value.Segments[0].Start);
        Assert.Equal(segments[0].End, stored.Value.Segments[0].End);
    }

    private static void AssertSegmentsCleared(FakeDownloadRepository repository, Guid jobId)
    {
        Assert.Equal(1, repository.UpdateCalls);
        var stored = repository.GetById(jobId);
        Assert.NotNull(stored);
        Assert.Empty(stored.Value.Segments);
        Assert.Equal(DownloadState.Completed, stored.Value.Job.State);
        Assert.Null(stored.Value.Job.QueueId);
    }

    private static DownloadJob CreateJob(string tempPath, string finalPath, long totalBytes, Guid queueId)
    {
        return new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/index.html",
            tempPath,
            finalPath,
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: totalBytes,
            receivedBytes: totalBytes,
            queueId: queueId);
    }

    private sealed class FakeDownloadRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, (DownloadJob Job, List<Segment> Segments)> _jobs = [];

        public int UpdateCalls { get; private set; }

        public void Seed(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            _jobs[job.Id] = (job, new List<Segment>(segments));
        }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs[job.Id] = (job, new List<Segment>(segments));
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            UpdateCalls++;
            _jobs[job.Id] = (job, new List<Segment>(segments));
        }

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
        {
            if (!_jobs.TryGetValue(id, out var stored))
            {
                return null;
            }

            return (stored.Job, stored.Segments);
        }

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
        {
            var matches = new List<DownloadJob>();
            foreach (var stored in _jobs.Values)
            {
                if (stored.Job.State == state)
                {
                    matches.Add(stored.Job);
                }
            }

            matches.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            return matches;
        }

        public IReadOnlyList<DownloadJob> List()
        {
            var jobs = new List<DownloadJob>();
            foreach (var stored in _jobs.Values)
            {
                jobs.Add(stored.Job);
            }

            jobs.Sort(static (left, right) => left.Id.CompareTo(right.Id));
            return jobs;
        }

        public void Remove(Guid id) => _jobs.Remove(id);
    }

    private sealed class IgnoringEventLogger : IDownloadEventLogger
    {
        public void LogError(string message, Exception error)
        {
        }
    }
}
