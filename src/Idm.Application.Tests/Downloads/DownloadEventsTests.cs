using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public class DownloadEventsTests
{
    [Fact]
    public void ThrowingListenerLeavesTheJobCompletedAndLogsWithoutTheFinalPath()
    {
        var arranged = Arrange(DownloadState.Assembling);
        try
        {
            InvalidOperationException? thrown = null;
            DownloadCompletedEventArgs? delivered = null;
            arranged.Events.DownloadCompleted += (_, args) =>
            {
                thrown = new InvalidOperationException(args.FinalPath);
                throw thrown;
            };
            arranged.Events.DownloadCompleted += (_, args) => delivered = args;

            var before = DateTimeOffset.UtcNow;
            var destination = arranged.Finalizer.Finalize(arranged.Job, arranged.Segments);

            Assert.Equal(arranged.FinalPath, destination);
            Assert.Equal(DownloadState.Completed, arranged.Job.State);
            Assert.NotNull(delivered);
            Assert.Equal(arranged.Job.Id, delivered.JobId);
            Assert.Equal(arranged.FinalPath, delivered.FinalPath);
            Assert.True(delivered.CompletedAt >= before.AddSeconds(-1));
            Assert.Equal(TimeSpan.Zero, delivered.CompletedAt.Offset);
            Assert.Equal(arranged.Payload, File.ReadAllBytes(arranged.FinalPath));
            Assert.False(File.Exists(arranged.TempPath));

            var stored = arranged.Repository.GetById(arranged.Job.Id);
            Assert.NotNull(stored);
            Assert.Equal(DownloadState.Completed, stored.Value.Job.State);
            Assert.Empty(stored.Value.Segments);

            var entry = Assert.Single(arranged.Logger.Entries);
            Assert.NotNull(thrown);
            Assert.Same(thrown, entry.Error);
            Assert.Contains("failed", entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(arranged.Job.Id.ToString("D"), entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(arranged.FinalPath, entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("idm-final-path-secret", entry.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            arranged.Root.Delete(recursive: true);
        }
    }

    [Fact]
    public void FinalPathIsDeliveredOnceWhenPublishIsCalledTwice()
    {
        var logger = new RecordingLogger();
        var events = new DownloadEvents(logger);
        var delivered = new List<DownloadCompletedEventArgs>();
        events.DownloadCompleted += (_, args) => delivered.Add(args);

        var jobId = Guid.NewGuid();
        var finalPath = Path.Combine(Path.GetTempPath(), "idm-final-path-secret", jobId.ToString("N"), "payload.bin");
        var job = new DownloadJob(
            jobId,
            "https://example.com/payload.bin",
            Path.Combine(Path.GetTempPath(), "idm-temp", "payload.bin.part"),
            finalPath,
            DownloadProtocol.Https,
            DownloadState.Assembling);

        var before = DateTimeOffset.UtcNow;
        events.PublishCompleted(job, finalPath);
        events.PublishCompleted(job, finalPath + ".second", virusScanningEnabled: true);

        var notice = Assert.Single(delivered);
        Assert.Equal(jobId, notice.JobId);
        Assert.Equal(finalPath, notice.FinalPath);
        Assert.True(notice.CompletedAt >= before.AddSeconds(-1));
        Assert.Equal(TimeSpan.Zero, notice.CompletedAt.Offset);
        Assert.Equal(DownloadState.Completed, job.State);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void ScanningEnabledSetsStateToScanning()
    {
        var arranged = Arrange(DownloadState.Assembling);
        try
        {
            var delivered = new List<string>();
            arranged.Events.DownloadCompleted += (_, _) => throw new InvalidOperationException("scan listener failed");
            arranged.Events.DownloadCompleted += (_, args) => delivered.Add(args.FinalPath);

            var destination = arranged.Finalizer.Finalize(
                arranged.Job,
                arranged.Segments,
                virusScanningEnabled: true);

            Assert.Equal(arranged.FinalPath, destination);
            Assert.Equal(arranged.FinalPath, Assert.Single(delivered));
            Assert.Equal(DownloadState.Scanning, arranged.Job.State);
            var stored = arranged.Repository.GetById(arranged.Job.Id);
            Assert.NotNull(stored);
            Assert.Equal(DownloadState.Scanning, stored.Value.Job.State);
            Assert.Empty(stored.Value.Segments);
            var entry = Assert.Single(arranged.Logger.Entries);
            Assert.DoesNotContain(arranged.FinalPath, entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("idm-final-path-secret", entry.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            arranged.Root.Delete(recursive: true);
        }
    }

    private static Arranged Arrange(DownloadState state)
    {
        var root = Directory.CreateTempSubdirectory("idm-events-");
        var finalPath = Path.Combine(root.FullName, "category", "idm-final-path-secret.bin");
        var tempPath = Path.Combine(root.FullName, "temp", "part.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
        var payload = new byte[] { 1, 2, 3, 4 };
        File.WriteAllBytes(tempPath, payload);
        var job = new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/file.bin",
            tempPath,
            finalPath,
            DownloadProtocol.Https,
            state,
            totalBytes: payload.Length,
            receivedBytes: payload.Length,
            queueId: Guid.NewGuid());
        IReadOnlyList<Segment> segments =
        [
            new Segment(job.Id, 0, payload.Length - 1, received: payload.Length, state: SegmentState.Complete),
        ];
        var repository = new FakeDownloadRepository();
        var logger = new RecordingLogger();
        var events = new DownloadEvents(logger);
        return new Arranged(
            root,
            tempPath,
            finalPath,
            payload,
            job,
            segments,
            repository,
            logger,
            events,
            new DownloadFinalizer(repository, events));
    }

    private sealed class Arranged(
        DirectoryInfo root,
        string tempPath,
        string finalPath,
        byte[] payload,
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        FakeDownloadRepository repository,
        RecordingLogger logger,
        DownloadEvents events,
        DownloadFinalizer finalizer)
    {
        public DirectoryInfo Root { get; } = root;

        public string TempPath { get; } = tempPath;

        public string FinalPath { get; } = finalPath;

        public byte[] Payload { get; } = payload;

        public DownloadJob Job { get; } = job;

        public IReadOnlyList<Segment> Segments { get; } = segments;

        public FakeDownloadRepository Repository { get; } = repository;

        public RecordingLogger Logger { get; } = logger;

        public DownloadEvents Events { get; } = events;

        public DownloadFinalizer Finalizer { get; } = finalizer;
    }

    private sealed class RecordingLogger : IDownloadEventLogger
    {
        public List<(string Message, Exception Error)> Entries { get; } = [];

        public void LogError(string message, Exception error)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(error);
            Entries.Add((message, error));
        }
    }

    private sealed class FakeDownloadRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, (DownloadJob Job, List<Segment> Segments)> _jobs = [];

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
}
