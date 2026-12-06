using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.App.Tests;

public sealed class ClipboardWatcherTests
{
    [Fact]
    public void WatchedZipTextUsesTheSilentAddPath()
    {
        RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "idm-clipboard-" + Guid.NewGuid().ToString("N"));
            var repository = new MemoryRepository();
            var viewModel = SilentViewModel(repository, root);
            var window = new MainWindow(viewModel);
            viewModel.ShowDroppedFileInfo = _ =>
                throw new InvalidOperationException("The file-info window was requested.");
            try
            {
                window.ApplyCaptureSettings(Settings("zip"));
                window.AcceptClipboardText("plain text");
                window.AcceptClipboardText("https://example.com/a.pdf");
                window.AcceptClipboardText("file:///C:/temp/a.zip");
                Assert.Empty(repository.List());

                window.AcceptClipboardText("https://example.com/a.zip");

                var job = Assert.Single(repository.List());
                Assert.Equal("https://example.com/a.zip", job.Url);
                Assert.Equal(DownloadProtocol.Https, job.Protocol);
                Assert.Equal(job.Id, Assert.Single(viewModel.Jobs).Id);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void WatchedZipTextRequestsFileInfoWithAClipboardSource()
    {
        RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "idm-clipboard-" + Guid.NewGuid().ToString("N"));
            var repository = new MemoryRepository();
            var viewModel = SpokenViewModel(repository, root);
            DownloadIntent? shown = null;
            var window = new MainWindow(viewModel);
            viewModel.ShowDroppedFileInfo = intent => shown = intent;
            try
            {
                window.ApplyCaptureSettings(Settings("zip"));
                window.AcceptClipboardText("https://example.com/a.zip");

                Assert.NotNull(shown);
                Assert.Equal(IntentSource.Clipboard, shown.Source);
                Assert.Equal("https://example.com/a.zip", shown.Url);
                Assert.Empty(repository.List());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void EmptyCaptureExtensionsTurnsWatchingOff()
    {
        RunOnSta(() =>
        {
            var repository = new MemoryRepository();
            var viewModel = new MainViewModel(repository, silentMode: false);
            var window = new MainWindow(viewModel)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                ShowActivated = false,
            };
            viewModel.ShowDroppedFileInfo = _ => { };
            try
            {
                window.Show();
                PumpDispatcher();
                window.ApplyCaptureSettings(Settings("zip"));
                Assert.True(window.IsClipboardWatching);

                window.ApplyCaptureSettings(Settings());
                Assert.False(window.IsClipboardWatching);
                window.AcceptClipboardText("https://example.com/a.zip");
                Assert.Empty(repository.List());
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static MainViewModel SilentViewModel(MemoryRepository repository, string root)
    {
        return new MainViewModel(
            repository,
            [General(root)],
            coordinator: new DownloadCoordinator(repository),
            silentMode: true);
    }

    private static MainViewModel SpokenViewModel(MemoryRepository repository, string root)
    {
        return new MainViewModel(
            repository,
            [General(root)],
            coordinator: new DownloadCoordinator(repository),
            silentMode: false);
    }

    private static Category General(string root)
    {
        return new Category(
            Guid.NewGuid(),
            "General",
            [],
            Path.Combine(root, "General"),
            rememberLastFolder: false);
    }

    private static AppSettings Settings(params string[] extensions)
    {
        return new AppSettings(extensions, [], [], null, AppTheme.Light, silentMode: false);
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(
            () => frame.Continue = false,
            DispatcherPriority.Background);
        Dispatcher.PushFrame(frame);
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
