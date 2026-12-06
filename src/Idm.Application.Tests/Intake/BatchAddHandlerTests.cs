using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class BatchAddHandlerTests
{
    [Fact]
    public void ThreeValidAddressesAndOneRejectedAddressCreateExactlyThreeTasksInTheChosenQueue()
    {
        var queueId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var (result, repository) = AddMixedBatch(queueId);

        Assert.Equal(3, result.Jobs.Count);
        Assert.Equal(3, repository.List().Count);
        Assert.Equal(
            [
                "https://example.com/a.bin",
                "https://example.com/b.bin",
                "https://example.com/c.bin",
            ],
            Urls(result.Jobs));
        Assert.All(repository.List(), job => Assert.Equal(queueId, job.QueueId));
        Assert.All(result.Jobs, job => Assert.Equal(queueId, job.QueueId));
        Assert.DoesNotContain(repository.List(), job => job.Url.Contains("javascript", StringComparison.OrdinalIgnoreCase));

        var rejected = Assert.Single(result.Rejected);
        Assert.Equal("javascript:alert(1)", rejected.Address);
        Assert.Equal(
            [AddDownloadErrors.SchemeNotAllowed, AddDownloadErrors.EmptyHost],
            rejected.ErrorKeys);
    }

    [Fact]
    public void AddedBatchTasksStayQueuedWhenImmediateStartIsOn()
    {
        var queueId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var (result, repository) = AddMixedBatch(queueId);

        Assert.True(result.ImmediateStartRequested);
        Assert.Equal(3, result.Jobs.Count);
        Assert.All(result.Jobs, job => Assert.Equal(DownloadState.Queued, job.State));
        Assert.All(repository.List(), job => Assert.Equal(DownloadState.Queued, job.State));
        Assert.Empty(repository.ListByState(DownloadState.Downloading));
        Assert.DoesNotContain(result.Jobs, job => job.State == DownloadState.Downloading);
        Assert.DoesNotContain(repository.List(), job => job.State == DownloadState.Resolving);
        Assert.Equal(3, repository.ListByState(DownloadState.Queued).Count);
    }

    private static (BatchAddResult Result, MemoryRepository Repository) AddMixedBatch(Guid queueId)
    {
        var repository = new MemoryRepository();
        var handler = new BatchAddHandler(repository);
        var category = new Category(
            Guid.NewGuid(),
            "General",
            [],
            Path.Combine(Path.GetTempPath(), "idm-batch"),
            rememberLastFolder: false);

        var result = handler.Add(
            [
                "https://example.com/a.bin",
                " https://example.com/b.bin ",
                "javascript:alert(1)",
                "https://example.com/c.bin",
            ],
            queueId,
            [category],
            startImmediately: true);

        return (result, repository);
    }

    private static List<string> Urls(IReadOnlyList<DownloadJob> jobs)
    {
        var urls = new List<string>(jobs.Count);
        foreach (var job in jobs)
        {
            urls.Add(job.Url);
        }

        return urls;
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
