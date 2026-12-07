using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.App.Views;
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

                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Show();
                PumpDispatcher();
                Assert.Same(viewModel.Jobs, list.ItemsSource);
                var sidebar = FindDescendant<CategoryTreeView>(window);
                Assert.NotNull(sidebar);
                Assert.InRange(sidebar.ActualWidth, 250, 270);
                var card = sidebar.FindName("SidebarCard") as Border;
                Assert.NotNull(card);
                Assert.Equal(new Thickness(12), card.Padding);
                Assert.Equal(new Thickness(1), card.BorderThickness);
                var grabber = Assert.Single(viewModel.Tree, node => node.Kind == TreeNodeKind.GrabberProjects);
                Assert.Equal(1, viewModel.AllDownloads.Count);
                Assert.Equal(1, viewModel.UnfinishedNode.Count);
                Assert.Equal(0, viewModel.FinishedNode.Count);
                Assert.Equal(0, grabber.Count);
                Assert.Equal("مشاريع الجالب", grabber.Title);
                Assert.Equal(FlowDirection.RightToLeft, window.FlowDirection);
                Assert.Equal(ResizeMode.CanResize, window.ResizeMode);
                Assert.Equal("مدير التحميل", window.Title);
                Assert.Equal(["المهام", "ملف", "التحميلات", "عرض", "مساعدة"], FindTopMenus(window));
                foreach (var header in new[] { "المهام", "ملف", "التحميلات", "عرض", "مساعدة" })
                {
                    var menu = RequireMenu(window, header);
                    Assert.True(menu.HasItems);
                    menu.IsSubmenuOpen = true;
                    PumpDispatcher();
                    Assert.True(menu.IsSubmenuOpen);
                    var popup = menu.Template.FindName("PART_Popup", menu) as Popup;
                    Assert.NotNull(popup);
                    Assert.True(popup.IsOpen);
                    menu.IsSubmenuOpen = false;
                }

                var add = FindButton(window, "إضافة رابط");
                Assert.NotNull(add);
                Assert.True(add.IsEnabled);
                var resume = FindButton(window, "استئناف");
                Assert.NotNull(resume);
                Assert.Same(viewModel.Commands.Start, resume.Command);
                var stop = FindButton(window, "إيقاف");
                Assert.NotNull(stop);
                Assert.Same(viewModel.Commands.Stop, stop.Command);
                var delete = FindButton(window, "حذف");
                Assert.NotNull(delete);
                Assert.Same(viewModel.Commands.Delete, delete.Command);
                foreach (var label in new[] { "إيقاف الكل", "حذف المكتملة", "المجدول", "بدء القائمة", "خيارات" })
                {
                    var enabled = FindButton(window, label);
                    Assert.NotNull(enabled);
                    Assert.True(enabled.IsEnabled);
                }

                var stopped = viewModel.StopAll();
                Assert.Equal(0, stopped);

                var texts = FindTexts(window);
                Assert.Contains("—", texts);
                Assert.Contains("سرعة التحميل الكلية", texts);
                Assert.DoesNotContain(texts, text => text.Contains("14.8", StringComparison.Ordinal));
                Assert.DoesNotContain(texts, text => text.Contains("IDM Studio", StringComparison.Ordinal));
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

    private static MenuItem RequireMenu(DependencyObject root, string header)
    {
        var match = FindMenu(root, header);
        Assert.NotNull(match);
        return match;
    }

    private static MenuItem? FindMenu(DependencyObject root, string header)
    {
        if (root is MenuItem self && Equals(self.Header, header))
        {
            return self;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject node)
            {
                var nested = FindMenu(node, header);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static Button? FindButton(DependencyObject root, string content)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is Button button && ButtonHasLabel(button, content))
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

    private static bool ButtonHasLabel(Button button, string content)
    {
        if (Equals(button.Content, content))
        {
            return true;
        }

        return ContainsText(button, content);
    }

    private static bool ContainsText(DependencyObject root, string content)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock block && block.Text == content)
            {
                return true;
            }

            if (child is DependencyObject node && ContainsText(node, content))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> FindTopMenus(DependencyObject root)
    {
        var headers = new List<string>();
        CollectMenus(root, headers);
        return headers;
    }

    private static void CollectMenus(DependencyObject root, List<string> headers)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is Menu menu)
            {
                foreach (var item in menu.Items)
                {
                    if (item is MenuItem menuItem && menuItem.Header is string header)
                    {
                        headers.Add(header);
                    }
                }

                continue;
            }

            CollectMenus(node, headers);
        }
    }

    private static List<string> FindTexts(DependencyObject root)
    {
        var texts = new List<string>();
        CollectTexts(root, texts);
        return texts;
    }

    private static void CollectTexts(DependencyObject root, List<string> texts)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock block && block.Text.Length > 0)
            {
                texts.Add(block.Text);
            }

            if (child is DependencyObject node)
            {
                CollectTexts(node, texts);
            }
        }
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
