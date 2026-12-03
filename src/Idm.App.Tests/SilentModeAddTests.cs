using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public sealed class SilentModeAddTests
{
    [Fact]
    public void SilentAddRecordsTheSuggestedFolderAndDoesNotRequestAWindow()
    {
        RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "idm-silent-" + Guid.NewGuid().ToString("N"));
            var compressed = new Category(
                Guid.NewGuid(),
                "Compressed",
                ["zip"],
                Path.Combine(root, "Compressed"),
                rememberLastFolder: false);
            var general = new Category(
                Guid.NewGuid(),
                "General",
                [],
                Path.Combine(root, "General"),
                rememberLastFolder: false);
            var repository = new MemoryRepository();
            var viewModel = new MainViewModel(
                repository,
                [compressed, general],
                coordinator: new DownloadCoordinator(repository),
                silentMode: true);
            viewModel.AddAddress = "https://files.example/reports/quarter.zip";
            viewModel.Commands.ShowFileInfo = () =>
                throw new InvalidOperationException("The file-info window was requested.");

            viewModel.Commands.Add.Execute(null);

            Assert.Equal(compressed.Folder, viewModel.SaveTargetFolder);
            var job = Assert.Single(repository.List());
            Assert.Equal(Path.Combine(compressed.Folder, "quarter.zip"), job.FinalPath);
            Assert.Equal(compressed.Id, job.CategoryId);
            Assert.Equal(job.Id, Assert.Single(viewModel.Jobs).Id);
        });
    }

    [Fact]
    public void AddWithSilentModeOffStillRequestsTheFileInfoDialog()
    {
        RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "idm-spoken-" + Guid.NewGuid().ToString("N"));
            var general = new Category(
                Guid.NewGuid(),
                "General",
                [],
                Path.Combine(root, "General"),
                rememberLastFolder: false);
            var repository = new MemoryRepository();
            var viewModel = new MainViewModel(
                repository,
                [general],
                coordinator: new DownloadCoordinator(repository),
                silentMode: false);
            var requested = 0;
            viewModel.Commands.ShowFileInfo = () => requested++;

            viewModel.Commands.Add.Execute(null);

            Assert.Equal(1, requested);
            Assert.Null(viewModel.SaveTargetFolder);
            Assert.Empty(repository.List());
        });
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

    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, (DownloadJob Job, IReadOnlyList<Segment> Segments)> _jobs = [];

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs[job.Id] = (job, segments);
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs[job.Id] = (job, segments);
        }

        public void Remove(Guid id) => _jobs.Remove(id);

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => _jobs.TryGetValue(id, out var stored) ? stored : null;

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

            return matches;
        }

        public IReadOnlyList<DownloadJob> List()
        {
            var jobs = new List<DownloadJob>(_jobs.Count);
            foreach (var stored in _jobs.Values)
            {
                jobs.Add(stored.Job);
            }

            return jobs;
        }
    }
}
