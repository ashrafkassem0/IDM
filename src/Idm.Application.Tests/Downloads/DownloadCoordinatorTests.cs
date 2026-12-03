using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public sealed class DownloadCoordinatorTests
{
    [Fact]
    public void QueuedJobStartsAsResolvingWithoutOpeningASocket()
    {
        var job = new DownloadJob(
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            "https://example.com/queued.bin",
            "queued.part",
            "queued.bin",
            DownloadProtocol.Https,
            DownloadState.Queued);
        var repository = new MemoryRepository();
        repository.Add(job, []);
        var coordinator = new DownloadCoordinator(repository);

        var state = coordinator.StartJob(job);

        Assert.Equal(DownloadState.Resolving, state);
        Assert.Equal(DownloadState.Resolving, job.State);
        var stored = repository.GetById(job.Id);
        Assert.NotNull(stored);
        Assert.Equal(DownloadState.Resolving, stored.Value.Job.State);
        AssertCoordinatorSourcesDoNotOpenASocket();
    }

    [Fact]
    public void StopQueueSetsSuppressCompletionForThatQueue()
    {
        var coordinator = new DownloadCoordinator(new MemoryRepository());
        var queueId = Guid.Parse("20000000-0000-0000-0000-00000000000c");
        var otherId = Guid.Parse("20000000-0000-0000-0000-00000000000d");

        Assert.False(coordinator.IsCompletionSuppressed(queueId));
        coordinator.StopQueue(queueId);

        Assert.True(coordinator.IsCompletionSuppressed(queueId));
        Assert.False(coordinator.IsCompletionSuppressed(otherId));
    }

    [Fact]
    public void DeleteJobRemovesTheTempFileAndKeepsTheFinishedFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-coord-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var tempPath = Path.Combine(directory, "file.part");
            var finalPath = Path.Combine(directory, "file.bin");
            File.WriteAllText(tempPath, "partial");
            File.WriteAllText(finalPath, "finished");
            var job = new DownloadJob(
                Guid.Parse("55555555-5555-5555-5555-555555555556"),
                "https://example.com/file.bin",
                tempPath,
                finalPath,
                DownloadProtocol.Https,
                DownloadState.Downloading);
            var repository = new MemoryRepository();
            repository.Add(job, []);
            var coordinator = new DownloadCoordinator(repository);

            coordinator.DeleteJob(job);

            Assert.Equal(DownloadState.Paused, job.State);
            Assert.False(File.Exists(tempPath));
            Assert.Equal("finished", File.ReadAllText(finalPath));
            Assert.Null(repository.GetById(job.Id));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void DeleteJobLeavesAFileThatIsAlreadyTheFinishedPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-coord-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "finished.bin");
            File.WriteAllText(path, "finished");
            var job = new DownloadJob(
                Guid.Parse("55555555-5555-5555-5555-555555555557"),
                "https://example.com/finished.bin",
                path,
                path,
                DownloadProtocol.Https,
                DownloadState.Completed);
            var repository = new MemoryRepository();
            repository.Add(job, []);

            new DownloadCoordinator(repository).DeleteJob(job);

            Assert.Equal("finished", File.ReadAllText(path));
            Assert.Null(repository.GetById(job.Id));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void AssertCoordinatorSourcesDoNotOpenASocket()
    {
        var root = FindProjectRoot("Idm.Application");
        var forbidden = new[]
        {
            "System.Net",
            "HttpClient",
            "TcpClient",
            "UdpClient",
            "Socket",
            "Dns.",
            "Idm.Engine",
        };

        foreach (var name in new[] { "DownloadCoordinator.cs", "IDownloadCoordinator.cs" })
        {
            var source = File.ReadAllText(Path.Combine(root, "Downloads", name));
            foreach (var token in forbidden)
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    private static string FindProjectRoot(string projectName)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, projectName, projectName + ".csproj");
                if (File.Exists(direct))
                {
                    return Path.Combine(current.FullName, projectName);
                }

                var nested = Path.Combine(current.FullName, "src", projectName, projectName + ".csproj");
                if (File.Exists(nested))
                {
                    return Path.Combine(current.FullName, "src", projectName);
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException(projectName + " sources were not found.");
    }

    private sealed class MemoryRepository : IDownloadRepository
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
            if (!_jobs.ContainsKey(job.Id))
            {
                throw new InvalidOperationException($"Download '{job.Id:D}' was not found.");
            }

            _jobs[job.Id] = (job, new List<Segment>(segments));
        }

        public void Remove(Guid id) => _jobs.Remove(id);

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
    }
}
