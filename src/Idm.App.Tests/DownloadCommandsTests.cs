using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;
using Xunit;

namespace Idm.App.Tests;

public sealed class DownloadCommandsTests
{
    [Fact]
    public void StartingAQueuedJobCallsTheCoordinatorAndBecomesResolving()
    {
        var job = CreateQueuedJob();
        var coordinator = new FakeCoordinator();
        var commands = new DownloadCommands(coordinator);
        commands.SelectedJob = job;

        Assert.True(commands.Start.CanExecute(null));
        commands.Start.Execute(null);

        Assert.Equal(job, Assert.Single(coordinator.Started));
        Assert.Equal(DownloadState.Resolving, job.State);
        Assert.Empty(coordinator.StoppedQueues);
    }

    [Fact]
    public void StoppingAQueueRecordsSuppressCompletion()
    {
        var queueId = Guid.Parse("20000000-0000-0000-0000-00000000000a");
        var coordinator = new FakeCoordinator();
        var commands = new DownloadCommands(coordinator);
        commands.SelectedQueueId = queueId;

        Assert.True(commands.Stop.CanExecute(null));
        commands.Stop.Execute(null);

        Assert.Equal(queueId, Assert.Single(coordinator.StoppedQueues));
        Assert.True(coordinator.SuppressCompletion);
        Assert.Empty(coordinator.Started);
    }

    [Fact]
    public void StartCannotExecuteWhenNothingIsSelected()
    {
        var coordinator = new FakeCoordinator();
        var commands = new DownloadCommands(coordinator);

        Assert.True(commands.Add.CanExecute(null));
        Assert.False(commands.Start.CanExecute(null));
        Assert.False(commands.Stop.CanExecute(null));
        Assert.False(commands.Delete.CanExecute(null));

        commands.Add.Execute(null);
        commands.Start.Execute(null);
        commands.Stop.Execute(null);
        commands.Delete.Execute(null);

        Assert.Equal(1, coordinator.AddCalls);
        Assert.Empty(coordinator.Started);
        Assert.Empty(coordinator.StoppedQueues);
        Assert.Empty(coordinator.Deleted);
        Assert.False(coordinator.SuppressCompletion);
    }

    [Fact]
    public void AddOpensTheFileInfoHookAfterTheCoordinatorAcceptsIt()
    {
        var coordinator = new FakeCoordinator();
        var commands = new DownloadCommands(coordinator);
        var opened = 0;
        commands.ShowFileInfo = () => opened++;

        commands.Add.Execute(null);

        Assert.Equal(1, coordinator.AddCalls);
        Assert.Equal(1, opened);
        Assert.Empty(coordinator.Started);
    }

    [Fact]
    public void DeleteCallsTheCoordinatorForTheSelectedJob()
    {
        var job = CreateQueuedJob();
        var coordinator = new FakeCoordinator();
        var commands = new DownloadCommands(coordinator);
        commands.SelectedJob = job;

        Assert.True(commands.Delete.CanExecute(null));
        commands.Delete.Execute(null);

        Assert.Equal(job, Assert.Single(coordinator.Deleted));
    }

    [Fact]
    public void CommandsDoNotReferenceTheEngineOrAnErrorDialog()
    {
        var root = FindProjectRoot("Idm.App");
        foreach (var name in new[] { "DownloadCommands.cs", "MainViewModel.cs" })
        {
            var source = File.ReadAllText(Path.Combine(root, "ViewModels", name));
            Assert.DoesNotContain("Idm.Engine", source, StringComparison.Ordinal);
            Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Net", source, StringComparison.Ordinal);
            Assert.DoesNotContain("MessageBox", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WindowStartOnASelectedQueuedJobBecomesResolving()
    {
        RunOnSta(() =>
        {
            var job = CreateQueuedJob();
            var coordinator = new FakeCoordinator();
            var viewModel = new MainViewModel(new ListingRepository(job), coordinator: coordinator);
            var item = Assert.Single(viewModel.Jobs);

            Assert.False(viewModel.Commands.Start.CanExecute(null));
            viewModel.SelectedItem = item;
            viewModel.Commands.Start.Execute(null);

            Assert.Equal(job, Assert.Single(coordinator.Started));
            Assert.Equal(DownloadState.Resolving, job.State);
            Assert.Equal(DownloadState.Resolving, item.State);
        });
    }

    [Fact]
    public void WindowStopOnAQueueRecordsSuppressCompletion()
    {
        RunOnSta(() =>
        {
            var queueId = Guid.Parse("20000000-0000-0000-0000-00000000000b");
            var queue = DownloadQueue.Main(queueId, "Download", parallelFiles: 1);
            var coordinator = new FakeCoordinator();
            var viewModel = new MainViewModel(
                new ListingRepository(),
                queues: [queue],
                coordinator: coordinator);
            var queueNode = Assert.Single(viewModel.Tree, node => node.Kind == TreeNodeKind.Queue);

            Assert.False(viewModel.Commands.Stop.CanExecute(null));
            viewModel.SelectedNode = queueNode;
            viewModel.Commands.Stop.Execute(null);

            Assert.Equal(queueId, Assert.Single(coordinator.StoppedQueues));
            Assert.True(coordinator.SuppressCompletion);
        });
    }

    private static DownloadJob CreateQueuedJob()
    {
        return new DownloadJob(
            Guid.Parse("55555555-5555-5555-5555-555555555555"),
            "https://example.com/queued.bin",
            "queued.part",
            "queued.bin",
            DownloadProtocol.Https,
            DownloadState.Queued);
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

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private sealed class FakeCoordinator : IDownloadCoordinator
    {
        public List<DownloadJob> Started { get; } = [];

        public List<Guid> StoppedQueues { get; } = [];

        public List<DownloadJob> Deleted { get; } = [];

        public int AddCalls { get; private set; }

        public bool SuppressCompletion { get; private set; }

        public void AddJob() => AddCalls++;

        public DownloadState StartJob(DownloadJob job)
        {
            ArgumentNullException.ThrowIfNull(job);
            Started.Add(job);
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Start);
            return job.State;
        }

        public DownloadState StopJob(DownloadJob job)
        {
            ArgumentNullException.ThrowIfNull(job);
            return job.State;
        }

        public void StopQueue(Guid queueId)
        {
            StoppedQueues.Add(queueId);
            SuppressCompletion = true;
        }

        public bool IsCompletionSuppressed(Guid queueId)
            => SuppressCompletion && StoppedQueues.Contains(queueId);

        public void DeleteJob(DownloadJob job)
        {
            ArgumentNullException.ThrowIfNull(job);
            Deleted.Add(job);
        }
    }

    private sealed class ListingRepository : IDownloadRepository
    {
        private readonly IReadOnlyList<DownloadJob> _jobs;

        public ListingRepository(params DownloadJob[] jobs)
        {
            _jobs = jobs;
        }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Remove(Guid id) => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List() => _jobs;
    }
}
