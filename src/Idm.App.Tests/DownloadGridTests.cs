using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Idm.App.Shell;
using Idm.App.Themes;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.App.Tests;

public sealed class DownloadGridTests
{
    [Fact]
    public void RowUsesTheJobAndLeavesMissingValuesAsADash()
    {
        var queue = DownloadQueue.Main(
            Guid.Parse("20000000-0000-0000-0000-000000000010"),
            "Night",
            parallelFiles: 1,
            startAt: new DateTimeOffset(2026, 12, 6, 7, 0, 0, TimeSpan.Zero));
        var downloading = Item(
            "https://cdn.example/report.zip",
            @"D:\files\report.zip",
            DownloadState.Downloading,
            total: 200,
            received: 50);
        Assert.Equal("report.zip", downloading.FileName);
        Assert.Equal(FileKind.Compressed, downloading.FileKind);
        Assert.Equal(RowStatusKind.Downloading, downloading.StatusKind);
        Assert.Equal(0.25d, downloading.ProgressRatio);
        Assert.Equal("25%", downloading.ProgressPercent);
        Assert.Equal(ByteText.Format(200), downloading.SizeText);
        Assert.Equal("—", downloading.SpeedText);
        Assert.Equal("—", downloading.RemainingText);
        Assert.Equal("—", downloading.LastAttemptText);
        Assert.Equal("—", downloading.QueueText);

        var paused = Item("https://cdn.example/notes.pdf", "notes.pdf", DownloadState.Paused, total: 100, received: 45);
        Assert.Equal(RowStatusKind.Paused, paused.StatusKind);
        Assert.Equal(0.45d, paused.ProgressRatio);
        Assert.Equal(FileKind.Document, paused.FileKind);

        var done = Item("https://cdn.example/song.mp3", "song.mp3", DownloadState.Completed, total: 10, received: 10);
        Assert.Equal(RowStatusKind.Completed, done.StatusKind);

        var scheduled = new DownloadItemViewModel(
            Job("https://cdn.example/clip.mp4", "clip.mp4", DownloadState.Queued, total: 80, received: 0, queue.Id),
            queue);
        Assert.Equal(RowStatusKind.Scheduled, scheduled.StatusKind);
        Assert.Equal(FileKind.Video, scheduled.FileKind);
        Assert.Contains("07:00", scheduled.ScheduledText, StringComparison.Ordinal);
        Assert.Contains("07:00", scheduled.QueueText, StringComparison.Ordinal);
        Assert.DoesNotContain("02:00", scheduled.ScheduledText, StringComparison.Ordinal);

        var unknown = Item("https://cdn.example/a.bin", "a.bin", DownloadState.Created, total: 0, received: 0);
        Assert.Equal("—", unknown.SizeText);
        Assert.Equal(0d, unknown.ProgressRatio);
        Assert.Equal(RowStatusKind.Plain, unknown.StatusKind);
    }

    [Fact]
    public void SearchHidesRowsWhoseFileNameDoesNotContainTheText()
    {
        RunOnSta(SearchAndSelectVisibleRows);
    }

    [Fact]
    public void DownloadingRowShowsASkyBarAtTheJobRatio()
    {
        RunOnSta(AssertStatusColorsAndBarWidth);
    }

    [Fact]
    public void FooterReadsFreeSpaceFromTheSaveFolderDrive()
    {
        RunOnSta(AssertFooterDiskAndSpeedLimit);
    }

    [Fact]
    public void GridMarkupDoesNotCopyTheSampleNumbers()
    {
        var root = FindProjectRoot("Idm.App");
        foreach (var relative in new[]
        {
            Path.Combine("Views", "DownloadGridView.xaml"),
            "MainWindow.xaml",
            Path.Combine("ViewModels", "MainViewModel.cs"),
            Path.Combine("ViewModels", "DownloadItemViewModel.cs"),
        })
        {
            var source = File.ReadAllText(Path.Combine(root, relative));
            Assert.DoesNotContain("428.5", source, StringComparison.Ordinal);
            Assert.DoesNotContain("16/16", source, StringComparison.Ordinal);
            Assert.DoesNotContain("11.4", source, StringComparison.Ordinal);
        }
    }

    private static void SearchAndSelectVisibleRows()
    {
        Window? window = null;
        try
        {
            var report = Job("https://cdn.example/other/report.pdf", "report.pdf", DownloadState.Queued, 10, 0);
            var notes = Job("https://cdn.example/report/notes.txt", "notes.txt", DownloadState.Queued, 10, 0);
            var coordinator = new FakeCoordinator();
            var viewModel = new MainViewModel(new MemoryRepository(report, notes), coordinator: coordinator);
            var reportItem = Assert.Single(viewModel.Jobs, item => item.FileName == "report.pdf");
            var notesItem = Assert.Single(viewModel.Jobs, item => item.FileName == "notes.txt");

            viewModel.FileNameQuery = "report";
            var filtered = CollectionView(viewModel);
            Assert.Equal(report.Id, Assert.Single(filtered).Id);
            Assert.DoesNotContain(filtered, item => item.Id == notes.Id);

            viewModel.FileNameQuery = "REPORT";
            Assert.Equal(report.Id, Assert.Single(CollectionView(viewModel)).Id);

            viewModel.FileNameQuery = "zzz";
            Assert.Empty(CollectionView(viewModel));

            viewModel.FileNameQuery = "";
            Assert.Equal(2, CollectionView(viewModel).Count);

            window = new MainWindow(viewModel);
            window.Show();
            PumpDispatcher();
            var search = FindDescendant<TextBox>(window);
            Assert.NotNull(search);
            search.Text = "notes";
            PumpDispatcher();

            var list = FindDescendant<ListView>(window);
            Assert.NotNull(list);
            Assert.Same(viewModel.Jobs, list.ItemsSource);
            var shown = Assert.Single(list.Items.Cast<DownloadItemViewModel>());
            Assert.Equal(notes.Id, shown.Id);

            viewModel.FileNameQuery = "notes";
            viewModel.AllVisibleChecked = true;
            Assert.True(notesItem.IsChecked);
            Assert.False(reportItem.IsChecked);
            Assert.True(viewModel.Commands.Start.CanExecute(null));
            viewModel.Commands.Start.Execute(null);
            Assert.Equal(notes, Assert.Single(coordinator.Started));

            viewModel.FileNameQuery = "";
            viewModel.AllVisibleChecked = false;
            notesItem.IsChecked = true;
            reportItem.IsChecked = true;
            var deleteCoordinator = coordinator;
            viewModel.Commands.Delete.Execute(null);
            Assert.Equal(2, deleteCoordinator.Deleted.Count);
            Assert.Contains(deleteCoordinator.Deleted, job => job.Id == report.Id);
            Assert.Contains(deleteCoordinator.Deleted, job => job.Id == notes.Id);
        }
        finally
        {
            window?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertStatusColorsAndBarWidth()
    {
        Window? window = null;
        try
        {
            var queue = DownloadQueue.Additional(
                Guid.Parse("20000000-0000-0000-0000-000000000011"),
                "Night",
                QueueMode.Download,
                parallelFiles: 1,
                startAt: new DateTimeOffset(2026, 12, 6, 7, 30, 0, TimeSpan.Zero));
            var downloadingJob = Job("https://cdn.example/report.zip", "report.zip", DownloadState.Downloading, 200, 50);
            var pausedJob = Job("https://cdn.example/notes.pdf", "notes.pdf", DownloadState.Paused, 100, 40);
            var scheduledJob = Job("https://cdn.example/clip.mp4", "clip.mp4", DownloadState.Queued, 80, 0, queue.Id);
            var viewModel = new MainViewModel(
                new MemoryRepository(downloadingJob, pausedJob, scheduledJob),
                queues: [queue]);
            var downloading = Assert.Single(viewModel.Jobs, item => item.Id == downloadingJob.Id);
            var paused = Assert.Single(viewModel.Jobs, item => item.Id == pausedJob.Id);
            var scheduled = Assert.Single(viewModel.Jobs, item => item.Id == scheduledJob.Id);

            window = new MainWindow(viewModel);
            ThemeService.Apply(window.Resources, AppTheme.Dark);
            window.Show();
            PumpDispatcher();
            window.UpdateLayout();

            var list = FindDescendant<ListView>(window);
            Assert.NotNull(list);
            var headers = list.View is GridView grid
                ? grid.Columns.Select(column => column.Header as string).Where(header => header is not null).ToList()
                : [];
            Assert.Equal(
                ["اسم الملف", "القائمة", "الحجم", "الحالة والتقدم", "الوقت المتبقي", "سرعة التحميل", "آخر محاولة"],
                headers);

            viewModel.ApplyJobSpeeds(new Dictionary<Guid, double> { [downloading.Id] = 100 });
            Assert.Equal("100 B/s", downloading.SpeedText);
            Assert.Equal("00:01", downloading.RemainingText);
            Assert.Equal("—", paused.SpeedText);

            var sky = Assert.IsType<SolidColorBrush>(window.FindResource(ThemeKeys.Sky)).Color;
            var amber = Assert.IsType<SolidColorBrush>(window.FindResource(ThemeKeys.Amber)).Color;
            var indigo = Assert.IsType<SolidColorBrush>(window.FindResource(ThemeKeys.Indigo)).Color;

            var downloadFill = FindFill(list, downloading);
            Assert.Equal(sky, BrushColor(downloadFill));
            AssertRatio(downloadFill, downloading.ProgressRatio);

            var pausedFill = FindFill(list, paused);
            Assert.Equal(amber, BrushColor(pausedFill));
            AssertRatio(pausedFill, paused.ProgressRatio);

            var scheduledRow = Container(list, scheduled);
            var badge = FindTagged(scheduledRow, "scheduled-badge");
            Assert.Equal(Visibility.Visible, badge.Visibility);
            var indigoSoft = Assert.IsType<SolidColorBrush>(window.FindResource(ThemeKeys.IndigoSoft)).Color;
            Assert.Equal(indigoSoft, BrushColor(badge));
            var label = VisualChild<TextBlock>(badge, block => Equals(block.Tag, "scheduled-label"));
            Assert.Contains("07:30", label.Text, StringComparison.Ordinal);
            Assert.Equal(indigo, BrushColor(label));
            Assert.DoesNotContain("02:00", scheduled.ScheduledText, StringComparison.Ordinal);
            Assert.Equal("0", viewModel.ConnectionBadgeText);
            var texts = FindTexts(window);
            Assert.Contains("0", texts);
            Assert.Contains("اتصال نشط", texts);
            Assert.DoesNotContain(texts, text => text.Contains("16/16", StringComparison.Ordinal));
        }
        finally
        {
            window?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertFooterDiskAndSpeedLimit()
    {
        var folder = Path.Combine(Path.GetTempPath(), "idm-grid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Window? window = null;
        try
        {
            var category = new Category(Guid.NewGuid(), "General", [], folder, rememberLastFolder: false);
            var limited = new AppSettings(
                [],
                [],
                [],
                new Quota(2 * 1024 * 1024, TimeSpan.FromSeconds(1)),
                AppTheme.Dark,
                silentMode: false);
            var viewModel = new MainViewModel(new MemoryRepository(), [category], settings: limited);
            var live = DiskFreeSpace.AvailableBytes(folder);
            Assert.Equal(folder, viewModel.SaveFolder);
            Assert.NotNull(live);
            Assert.NotNull(viewModel.FreeBytes);
            Assert.InRange(Math.Abs(viewModel.FreeBytes.Value - live.Value), 0, 512L * 1024 * 1024);
            Assert.Contains(ByteText.Format(viewModel.FreeBytes.Value), viewModel.FreeSpaceText, StringComparison.Ordinal);
            Assert.Contains("2.00 MB/s", viewModel.SpeedLimitText, StringComparison.Ordinal);
            Assert.DoesNotContain("428.5", viewModel.FreeSpaceText, StringComparison.Ordinal);

            var unlimited = new MainViewModel(new MemoryRepository());
            Assert.Null(unlimited.SaveFolder);
            Assert.Null(unlimited.FreeBytes);
            Assert.Contains("—", unlimited.FreeSpaceText, StringComparison.Ordinal);
            Assert.Contains("غير محدود", unlimited.SpeedLimitText, StringComparison.Ordinal);

            window = new MainWindow(viewModel);
            window.Show();
            PumpDispatcher();
            var texts = FindTexts(window);
            Assert.Contains(viewModel.FreeSpaceText, texts);
            Assert.Contains(viewModel.SpeedLimitText, texts);
            Assert.Contains(viewModel.VisibleSummary, texts);

            var dataRoot = Path.GetPathRoot(Path.GetFullPath(@"D:\"));
            var tempRoot = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(dataRoot)
                || string.Equals(dataRoot, tempRoot, StringComparison.OrdinalIgnoreCase)
                || DiskFreeSpace.AvailableBytes(dataRoot) is not long dataBytes)
            {
                return;
            }

            var dataCategory = new Category(Guid.NewGuid(), "Data", [], dataRoot, rememberLastFolder: false);
            var switched = new MainViewModel(new MemoryRepository(), [category, dataCategory]);
            Assert.Equal(folder, switched.SaveFolder);
            switched.SelectedNode = Assert.Single(switched.AllDownloads.Children!, node => node.Id == dataCategory.Id);
            Assert.Equal(dataRoot, switched.SaveFolder);
            Assert.NotNull(switched.FreeBytes);
            Assert.InRange(Math.Abs(switched.FreeBytes.Value - dataBytes), 0, 512L * 1024 * 1024);
            Assert.NotEqual(viewModel.FreeBytes, switched.FreeBytes);
        }
        finally
        {
            window?.Close();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static List<DownloadItemViewModel> CollectionView(MainViewModel viewModel)
        => System.Windows.Data.CollectionViewSource.GetDefaultView(viewModel.Jobs).Cast<DownloadItemViewModel>().ToList();

    private static void AssertRatio(FrameworkElement fill, double ratio)
    {
        var grid = Assert.IsType<Grid>(VisualTreeHelper.GetParent(fill));
        Assert.True(grid.ActualWidth > 0, "The progress bar was not measured.");
        var expected = grid.ActualWidth * ratio;
        Assert.InRange(fill.ActualWidth, expected - 2, expected + 2);
    }

    private static Border FindFill(ListView list, DownloadItemViewModel item)
    {
        var row = Container(list, item);
        return FindTagged(row, "progress-fill");
    }

    private static ListViewItem Container(ListView list, DownloadItemViewModel item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        var row = list.ItemContainerGenerator.ContainerFromItem(item) as ListViewItem;
        Assert.NotNull(row);
        row.UpdateLayout();
        return row;
    }

    private static Border FindTagged(DependencyObject root, string tag)
    {
        var found = FindVisual(root, element => element is Border border && Equals(border.Tag, tag));
        return Assert.IsType<Border>(found);
    }

    private static T VisualChild<T>(DependencyObject root, Func<T, bool> match)
        where T : DependencyObject
    {
        var found = FindVisual(root, element => element is T candidate && match(candidate));
        return Assert.IsType<T>(found);
    }

    private static DependencyObject? FindVisual(DependencyObject root, Func<DependencyObject, bool> match)
    {
        if (match(root))
        {
            return root;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var nested = FindVisual(VisualTreeHelper.GetChild(root, index), match);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static Color BrushColor(DependencyObject element)
    {
        var brush = element switch
        {
            Border border => border.Background,
            TextBlock block => block.Foreground,
            _ => null,
        };
        return Assert.IsType<SolidColorBrush>(brush).Color;
    }

    private static DownloadItemViewModel Item(
        string url,
        string finalPath,
        DownloadState state,
        long total,
        long received)
        => new(Job(url, finalPath, state, total, received, queueId: null));

    private static DownloadJob Job(
        string url,
        string finalPath,
        DownloadState state,
        long total,
        long received,
        Guid? queueId = null)
    {
        return new DownloadJob(
            Guid.NewGuid(),
            url,
            finalPath + ".part",
            finalPath,
            DownloadProtocol.Https,
            state,
            total,
            received,
            queueId);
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

    private sealed class FakeCoordinator : IDownloadCoordinator
    {
        public List<DownloadJob> Started { get; } = [];

        public List<DownloadJob> Deleted { get; } = [];

        public void AddJob()
        {
        }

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
        }

        public bool IsCompletionSuppressed(Guid queueId) => false;

        public void DeleteJob(DownloadJob job)
        {
            ArgumentNullException.ThrowIfNull(job);
            Deleted.Add(job);
        }
    }

    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly IReadOnlyList<DownloadJob> _jobs;

        public MemoryRepository(params DownloadJob[] jobs)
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
