using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.App.Tests;

public sealed class MainWindowTests
{
    [Fact]
    public void TemporaryDatabaseWindowClosesWithoutStartingDownload()
    {
        RunOnSta(ShowLoadedWindow);
    }

    [Fact]
    public void WorkerProgressIsPostedOntoTheDispatcher()
    {
        RunOnSta(ReportProgressFromWorker);
    }

    private static void ShowLoadedWindow()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-window-" + Guid.NewGuid().ToString("N"));
        var databasePath = Path.Combine(directory, "idm.db");
        try
        {
            var job = new DownloadJob(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                "https://example.com/stored.bin",
                "stored.part",
                "stored.bin",
                DownloadProtocol.Https);

            using (var database = new IdmDb(databasePath))
            {
                IDownloadRepository repository = new SqliteDownloadRepository(database);
                var empty = new MainViewModel(repository);
                Assert.Empty(empty.Jobs);

                var emptyWindow = new MainWindow(empty);
                Assert.Same(empty, emptyWindow.DataContext);
                var emptyClosed = false;
                emptyWindow.Closed += (_, _) => emptyClosed = true;
                emptyWindow.Show();
                emptyWindow.Close();
                Assert.True(emptyClosed);
                Assert.False(emptyWindow.IsVisible);

                Assert.Empty(repository.List());
                repository.Add(job, []);

                var viewModel = new MainViewModel(repository);
                var item = Assert.Single(viewModel.Jobs);
                Assert.Equal(job.Id, item.Id);
                Assert.Equal(DownloadState.Created, item.State);
                Assert.Equal(0, item.ReceivedBytes);

                var window = new MainWindow(viewModel);
                Assert.Same(viewModel, window.DataContext);
                var list = FindDescendant<ListView>(window);
                Assert.NotNull(list);
                var tree = FindDescendant<TreeView>(window);
                Assert.NotNull(tree);

                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Show();
                PumpDispatcher();
                Assert.Same(viewModel.Jobs, list.ItemsSource);
                Assert.Same(viewModel.Tree, tree.ItemsSource);
                var grabber = Assert.Single(viewModel.Tree);
                Assert.Equal(TreeNodeKind.GrabberProjects, grabber.Kind);
                Assert.Equal("مشاريع الجالب", grabber.Title);
                Assert.Equal(FlowDirection.RightToLeft, window.FlowDirection);
                Assert.Equal("مدير التحميل", window.Title);
                Assert.NotNull(FindButton(window, "إضافة"));
                Assert.NotNull(FindButton(window, "بدء"));
                Assert.NotNull(FindButton(window, "إيقاف"));
                Assert.NotNull(FindButton(window, "حذف"));
                Assert.NotNull(grabber.Children);
                Assert.Empty(grabber.Children);
                var shown = Assert.IsType<DownloadItemViewModel>(Assert.Single(list.Items));
                Assert.Equal(job.Id, shown.Id);
                Assert.Equal(job.Url, shown.Url);
                window.Close();

                Assert.True(closed);
                Assert.False(window.IsVisible);
                Assert.Equal(DownloadState.Created, item.State);
                Assert.Equal(0, item.ReceivedBytes);

                var stored = Assert.Single(repository.List());
                Assert.Equal(job.Id, stored.Id);
                Assert.Equal(DownloadState.Created, stored.State);
                Assert.Equal(0, stored.ReceivedBytes);
                Assert.Empty(repository.ListByState(DownloadState.Downloading));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }

            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void ReportProgressFromWorker()
    {
        try
        {
            var job = new DownloadJob(
                Guid.Parse("44444444-4444-4444-4444-444444444444"),
                "https://example.com/progress.bin",
                "progress.part",
                "progress.bin",
                DownloadProtocol.Http,
                totalBytes: 10,
                receivedBytes: 1);
            var viewModel = new MainViewModel(new SingleJobRepository(job));
            var item = Assert.Single(viewModel.Jobs);
            Assert.Equal(1, item.ReceivedBytes);
            Assert.Equal(10, item.TotalBytes);

            var worker = new Thread(() => viewModel.Progress.Report(new JobProgressUpdate(job.Id, 40, 100)));
            worker.IsBackground = true;
            worker.Start();
            if (!worker.Join(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException("The progress report did not return. The worker must post to the dispatcher.");
            }

            Assert.Equal(1, item.ReceivedBytes);
            Assert.Equal(10, item.TotalBytes);

            PumpDispatcher();

            Assert.Equal(40, item.ReceivedBytes);
            Assert.Equal(100, item.TotalBytes);
            Assert.Equal(DownloadState.Created, item.State);
        }
        finally
        {
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static Button? FindButton(DependencyObject root, string content)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is Button button && Equals(button.Content, content))
            {
                return button;
            }

            if (child is DependencyObject node)
            {
                var nested = FindButton(node, content);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T found)
            {
                return found;
            }

            if (child is DependencyObject node)
            {
                var nested = FindDescendant<T>(node);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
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

    private sealed class SingleJobRepository : IDownloadRepository
    {
        private readonly DownloadJob _job;

        public SingleJobRepository(DownloadJob job)
        {
            _job = job;
        }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List() => [_job];

        public void Remove(Guid id) => throw new NotSupportedException();
    }
}
