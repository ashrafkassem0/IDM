using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class GrabberDownloaderTests
{
    [Fact]
    public void RepeatedFailureStopsAtTwoAttempts()
    {
        var starter = new FailingStarter();
        var repository = new MemoryRepository();
        var downloader = new GrabberDownloader(starter, new BatchAddHandler(repository));
        var project = Project();
        var first = new GrabberDownloadFile(project.Id, "https://example.com/a.bin");
        var second = new GrabberDownloadFile(project.Id, "https://example.com/b.bin");

        downloader.Start(project, [first, second]);

        Assert.Equal(2, first.Attempts);
        Assert.Equal(2, second.Attempts);
        Assert.True(first.Failed);
        Assert.True(second.Failed);
        Assert.False(first.Started);
        Assert.False(second.Started);
        Assert.Equal(4, starter.Calls);
        Assert.Equal([first, first, second, second], starter.Files);
        Assert.Empty(repository.List());

        downloader.Start(project, [first, second]);

        Assert.Equal(2, first.Attempts);
        Assert.Equal(2, second.Attempts);
        Assert.Equal(4, starter.Calls);
        Assert.Empty(repository.List());
    }

    [Fact]
    public void SecondStartAttemptCanSucceedWithoutMarkingTheFileFailed()
    {
        var starter = new FailThenStartStarter();
        var repository = new MemoryRepository();
        var downloader = new GrabberDownloader(starter, new BatchAddHandler(repository));
        var project = Project();
        var file = new GrabberDownloadFile(project.Id, "https://example.com/once.bin");
        var next = new GrabberDownloadFile(project.Id, "https://example.com/next.bin");

        downloader.Start(project, [file, next]);

        Assert.Equal(2, file.Attempts);
        Assert.True(file.Started);
        Assert.False(file.Failed);
        Assert.Equal(1, next.Attempts);
        Assert.True(next.Started);
        Assert.False(next.Failed);
        Assert.Equal(3, starter.Calls);
        Assert.Empty(repository.List());
    }

    [Fact]
    public void AddingToTheMainListCreatesADownloadJobAndDoesNotIncrementTheGrabberAttemptCounter()
    {
        var starter = new FailingStarter();
        var repository = new MemoryRepository();
        var downloader = new GrabberDownloader(starter, new BatchAddHandler(repository));
        var project = Project();
        var failed = new GrabberDownloadFile(project.Id, "https://example.com/unstable.bin");
        var fresh = new GrabberDownloadFile(project.Id, "https://example.com/fresh.bin");

        downloader.Start(project, [failed]);
        Assert.Equal(GrabberDownloader.MaxStartAttempts, failed.Attempts);
        Assert.True(failed.Failed);
        var callsAfterFailure = starter.Calls;

        var queueId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var folder = Path.Combine(Path.GetTempPath(), "idm-grabber-main");
        var category = new Category(
            Guid.NewGuid(),
            "General",
            [],
            folder,
            rememberLastFolder: false);

        var result = downloader.AddSelectionToMainList(
            project,
            [failed, fresh],
            queueId,
            [category],
            startImmediately: false);

        Assert.Equal(2, failed.Attempts);
        Assert.True(failed.Failed);
        Assert.Equal(0, fresh.Attempts);
        Assert.False(fresh.Failed);
        Assert.False(fresh.Started);
        Assert.Equal(callsAfterFailure, starter.Calls);
        Assert.False(result.ImmediateStartRequested);
        Assert.Equal(2, result.Jobs.Count);
        Assert.Empty(result.Rejected);
        Assert.Equal(2, repository.List().Count);

        var unstable = Assert.Single(repository.List(), job => job.Url == failed.Url);
        var added = Assert.Single(repository.List(), job => job.Url == fresh.Url);
        AssertQueuedInCategory(unstable, queueId, category, Path.Combine(folder, "unstable.bin"));
        AssertQueuedInCategory(added, queueId, category, Path.Combine(folder, "fresh.bin"));
        Assert.All(result.Jobs, job => Assert.Equal(0, job.Attempts));
    }

    private static void AssertQueuedInCategory(
        DownloadJob job,
        Guid queueId,
        Category category,
        string finalPath)
    {
        Assert.Equal(DownloadState.Queued, job.State);
        Assert.Equal(0, job.Attempts);
        Assert.Equal(queueId, job.QueueId);
        Assert.Equal(category.Id, job.CategoryId);
        Assert.Equal(finalPath, job.FinalPath);
    }

    private static GrabberProject Project()
        => new(
            Guid.NewGuid(),
            "Site",
            string.Empty,
            "https://example.com/index.html",
            [],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: false,
            [],
            [],
            currentSiteDepth: 1,
            otherSitesDepth: 0);

    /// <summary>Every start fails. No socket is opened.</summary>
    private sealed class FailingStarter : IGrabberFileStarter
    {
        public int Calls { get; private set; }

        public List<GrabberDownloadFile> Files { get; } = [];

        public bool TryStart(GrabberDownloadFile file)
        {
            ArgumentNullException.ThrowIfNull(file);
            Calls++;
            Files.Add(file);
            return false;
        }
    }

    /// <summary>The first start fails. Every later start is accepted. No socket is opened.</summary>
    private sealed class FailThenStartStarter : IGrabberFileStarter
    {
        private bool _failedOnce;

        public int Calls { get; private set; }

        public bool TryStart(GrabberDownloadFile file)
        {
            ArgumentNullException.ThrowIfNull(file);
            Calls++;
            if (!_failedOnce)
            {
                _failedOnce = true;
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Copies each job at the moment it is written, so a later field change is invisible
    /// until <see cref="Update"/> stores it. That matches the SQLite store.
    /// </summary>
    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, DownloadJob> _jobs = [];

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs.Add(job.Id, Copy(job));
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            if (!_jobs.ContainsKey(job.Id))
            {
                throw new InvalidOperationException("The job was not stored.");
            }

            _jobs[job.Id] = Copy(job);
        }

        public void Remove(Guid id) => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => _jobs.TryGetValue(id, out var job) ? (job, []) : null;

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
        {
            var matches = new List<DownloadJob>();
            foreach (var job in _jobs.Values)
            {
                if (job.State == state)
                {
                    matches.Add(job);
                }
            }

            return matches;
        }

        public IReadOnlyList<DownloadJob> List()
        {
            var jobs = new List<DownloadJob>(_jobs.Count);
            foreach (var job in _jobs.Values)
            {
                jobs.Add(job);
            }

            return jobs;
        }

        private static DownloadJob Copy(DownloadJob job)
        {
            return new DownloadJob(
                job.Id,
                job.Url,
                job.TempPath,
                job.FinalPath,
                job.Protocol,
                job.State,
                job.TotalBytes,
                job.ReceivedBytes,
                job.QueueId,
                job.Attempts,
                job.ETag,
                job.LastModified,
                job.CategoryId);
        }
    }
}
