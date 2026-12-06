using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public sealed class DownloadDetailsWindowTests
{
    [Fact]
    public void DoubleClickOpensThatJobAndSizesEachSegmentBar()
    {
        RunOnSta(AssertClickedJobAndSegmentBars);
    }

    [Fact]
    public void HideKeepsTheDownloadAndCancelLeavesTheRow()
    {
        RunOnSta(AssertHideAndCancelLeaveTheJob);
    }

    [Fact]
    public void PauseStopsOnlyTheOpenedJob()
    {
        RunOnSta(AssertPauseStopsOnlyTheOpenedJob);
    }

    [Fact]
    public void LimiterAndCompletionStayDisabled()
    {
        RunOnSta(AssertLimiterAndCompletionStayDisabled);
    }

    [Fact]
    public void ForeignSegmentsStayOutAndAnEmptyRecordHidesResume()
    {
        var beta = Job("https://beta.example/beta-unique.bin", @"D:\beta\beta-unique.bin", DownloadState.Downloading, 1000, 250);
        var other = Job("https://alpha.example/alpha-unique.bin", @"D:\alpha\alpha-unique.bin", DownloadState.Downloading, 5000, 777);
        var stranger = new Segment(Guid.NewGuid(), 0, 9, received: 654, state: SegmentState.Active);
        var first = new Segment(beta.Id, 100, 199, received: 20, state: SegmentState.Pending);
        var second = new Segment(beta.Id, 0, 99, received: 80, state: SegmentState.Active);
        var item = new DownloadItemViewModel(beta);
        var paused = 0;
        var model = new DownloadDetailsViewModel(item, beta, [stranger, first, second], () => paused++);

        Assert.Equal(beta.Id, model.JobId);
        Assert.Equal(2, model.Segments.Count);
        Assert.Equal(beta.Id, model.Segments[0].DownloadId);
        Assert.Equal(0.8d, model.Segments[0].ProgressRatio);
        Assert.Equal("80 B", model.Segments[0].ReceivedText);
        Assert.Equal(0.2d, model.Segments[1].ProgressRatio);
        Assert.True(model.ResumeSupported);
        Assert.Equal("1", model.ConnectionText);
        Assert.Equal("250 B / 1000 B", model.DownloadedText);
        Assert.DoesNotContain("654", model.Segments[0].ReceivedText, StringComparison.Ordinal);

        model.Pause();
        Assert.Equal(1, paused);
        model.Release();

        var emptyItem = new DownloadItemViewModel(other);
        var empty = new DownloadDetailsViewModel(emptyItem, other, [stranger], () => { });
        Assert.Empty(empty.Segments);
        Assert.False(empty.ResumeSupported);
        Assert.Equal("—", empty.ConnectionText);
        empty.Release();

        Assert.Throws<ArgumentException>(() => new DownloadDetailsViewModel(item, other, [], () => { }));
        Assert.Equal(1d, DownloadSegmentRow.RatioOf(new Segment(beta.Id, 0, 9, received: 50, state: SegmentState.Complete)));
        Assert.Equal(0d, DownloadSegmentRow.RatioOf(new Segment(beta.Id, 0, 9, received: 0, state: SegmentState.Pending)));
    }

    [Fact]
    public void DetailsMarkupDoesNotCopyTheSampleAndKeepsFileInfo()
    {
        var root = FindProjectRoot("Idm.App");
        foreach (var relative in new[]
        {
            Path.Combine("Views", "DownloadDetailsWindow.xaml"),
            Path.Combine("Views", "DownloadDetailsWindow.xaml.cs"),
            Path.Combine("ViewModels", "DownloadDetailsViewModel.cs"),
        })
        {
            var source = File.ReadAllText(Path.Combine(root, relative));
            Assert.DoesNotContain("HTTP/2", source, StringComparison.Ordinal);
            Assert.DoesNotContain("TLS 1.3", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Ubuntu", source, StringComparison.Ordinal);
            Assert.DoesNotContain("11.4", source, StringComparison.Ordinal);
            Assert.DoesNotContain("3.65", source, StringComparison.Ordinal);
            Assert.DoesNotContain("5.70", source, StringComparison.Ordinal);
            Assert.DoesNotContain("64.0", source, StringComparison.Ordinal);
            Assert.DoesNotContain("02:18", source, StringComparison.Ordinal);
            Assert.DoesNotContain("جاري التحميل", source, StringComparison.Ordinal);
        }

        var main = File.ReadAllText(Path.Combine(root, "MainWindow.xaml.cs"));
        Assert.Contains("new DownloadInfoWindow", main, StringComparison.Ordinal);
        var grid = File.ReadAllText(Path.Combine(root, "Views", "DownloadGridView.xaml.cs"));
        Assert.Contains("MouseLeftButtonDownEvent", grid, StringComparison.Ordinal);
        Assert.Contains("e.ClickCount < 2", grid, StringComparison.Ordinal);
    }

    private static void AssertClickedJobAndSegmentBars()
    {
        Window? main = null;
        try
        {
            var alpha = Job(
                "https://alpha.example/alpha-unique.bin",
                @"D:\alpha\alpha-unique.bin",
                DownloadState.Downloading,
                5000,
                777);
            var beta = Job(
                "https://beta.example/beta-unique.bin",
                @"D:\beta\beta-unique.bin",
                DownloadState.Downloading,
                1000,
                250);
            var gamma = Job(
                "https://gamma.example/gamma-unique.bin",
                @"D:\gamma\gamma-unique.bin",
                DownloadState.Queued,
                0,
                0);
            var stranger = new Segment(alpha.Id, 0, 9, received: 654, state: SegmentState.Active);
            var later = new Segment(beta.Id, 100, 199, received: 20, state: SegmentState.Pending);
            var earlier = new Segment(beta.Id, 0, 99, received: 80, state: SegmentState.Active);
            var repository = new MemoryRepository(
                (alpha, [new Segment(alpha.Id, 0, 499, received: 777, state: SegmentState.Active)]),
                (beta, [later, earlier, stranger]),
                (gamma, []));
            var viewModel = new MainViewModel(repository, coordinator: new DownloadCoordinator(repository));
            var alphaItem = Assert.Single(viewModel.Jobs, item => item.Id == alpha.Id);
            var betaItem = Assert.Single(viewModel.Jobs, item => item.Id == beta.Id);
            var gammaItem = Assert.Single(viewModel.Jobs, item => item.Id == gamma.Id);

            main = new MainWindow(viewModel);
            main.Show();
            PumpDispatcher();
            viewModel.SelectedItem = alphaItem;

            var list = FindDescendant<ListView>(main);
            var grid = FindDescendant<DownloadGridView>(main);
            Assert.NotNull(list);
            Assert.NotNull(grid);
            grid.OpenFromClickSource(list);
            PumpDispatcher();
            Assert.Empty(main.OwnedWindows.OfType<DownloadDetailsWindow>());

            var details = OpenByDoubleClick(main, grid, list, betaItem);
            Assert.Equal(beta.Id, details.JobId);
            Assert.NotEqual(alpha.Id, details.JobId);
            Assert.Same(alphaItem, viewModel.SelectedItem);

            var model = Assert.IsType<DownloadDetailsViewModel>(details.DataContext);
            Assert.Equal(beta.Url, model.Url);
            Assert.Equal(beta.FinalPath, model.SavePath);
            Assert.Equal(2, model.Segments.Count);
            Assert.Equal(0.8d, model.Segments[0].ProgressRatio);
            Assert.Equal(0.2d, model.Segments[1].ProgressRatio);
            Assert.All(model.Segments, row => Assert.Equal(beta.Id, row.DownloadId));

            Assert.Equal(Visibility.Visible, FindById<Border>(details, "details-resume").Visibility);
            Assert.Equal("https://beta.example/beta-unique.bin", FindById<TextBlock>(details, "details-url").Text);
            Assert.Equal(@"D:\beta\beta-unique.bin", FindById<TextBlock>(details, "details-path").Text);
            Assert.Equal("beta-unique.bin", FindById<TextBlock>(details, "details-file-name").Text);
            Assert.Contains("25%", FindById<TextBlock>(details, "details-headline").Text, StringComparison.Ordinal);
            Assert.Equal("250 B / 1000 B", FindById<TextBlock>(details, "details-downloaded").Text);
            Assert.Equal("—", FindById<TextBlock>(details, "details-speed").Text);
            Assert.Equal("—", FindById<TextBlock>(details, "details-remaining").Text);
            Assert.Equal("1", FindById<TextBlock>(details, "details-connections").Text);
            Assert.Equal("المقاطع المعروفة: 2", FindById<TextBlock>(details, "details-known-segments").Text);
            Assert.DoesNotContain("alpha-unique", FindById<TextBlock>(details, "details-url").Text, StringComparison.Ordinal);
            Assert.DoesNotContain("654", FindById<TextBlock>(details, "details-downloaded").Text, StringComparison.Ordinal);

            var fills = FindTagged(details, "segment-fill");
            Assert.Equal(2, fills.Count);
            AssertRatio(fills[0], 0.8d);
            AssertRatio(fills[1], 0.2d);
            AssertRatio(Assert.Single(FindTagged(details, "overall-fill")), 0.25d);

            details.Close();
            PumpDispatcher();

            var empty = OpenByDoubleClick(main, grid, list, gammaItem);
            Assert.Equal(gamma.Id, empty.JobId);
            Assert.Equal(Visibility.Collapsed, FindById<Border>(empty, "details-resume").Visibility);
            Assert.Equal("—", FindById<TextBlock>(empty, "details-connections").Text);
            Assert.Equal("المقاطع المعروفة: 0", FindById<TextBlock>(empty, "details-known-segments").Text);
            Assert.Empty(FindTagged(empty, "segment-fill"));
            Assert.DoesNotContain("beta-unique", FindById<TextBlock>(empty, "details-file-name").Text, StringComparison.Ordinal);
        }
        finally
        {
            CloseOwned(main);
            main?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertHideAndCancelLeaveTheJob()
    {
        Window? main = null;
        try
        {
            var job = Job(
                "https://keep.example/keep-unique.bin",
                @"D:\keep\keep-unique.bin",
                DownloadState.Downloading,
                400,
                100);
            var repository = new MemoryRepository(
                (job, [new Segment(job.Id, 0, 99, received: 40, state: SegmentState.Active)]));
            var viewModel = new MainViewModel(repository, coordinator: new DownloadCoordinator(repository));
            var item = Assert.Single(viewModel.Jobs);

            main = new MainWindow(viewModel);
            main.Show();
            PumpDispatcher();
            var list = FindDescendant<ListView>(main);
            var grid = FindDescendant<DownloadGridView>(main);
            Assert.NotNull(list);
            Assert.NotNull(grid);
            var details = OpenByDoubleClick(main, grid, list, item);

            Click(FindById<Button>(details, "details-hide"));
            PumpDispatcher();

            Assert.False(details.IsVisible);
            Assert.Equal(DownloadState.Downloading, item.State);
            Assert.Equal(DownloadState.Downloading, repository.GetById(job.Id)!.Value.Job.State);
            Assert.Contains(viewModel.Jobs, row => row.Id == job.Id);
            Assert.Empty(repository.Removed);

            Click(FindById<Button>(details, "details-cancel"));
            PumpDispatcher();

            Assert.False(details.IsVisible);
            Assert.Equal(DownloadState.Downloading, item.State);
            Assert.NotNull(repository.GetById(job.Id));
            Assert.Contains(viewModel.Jobs, row => row.Id == job.Id);
            Assert.Empty(repository.Removed);
            Assert.Equal(@"D:\keep\keep-unique.bin", repository.GetById(job.Id)!.Value.Job.FinalPath);
        }
        finally
        {
            CloseOwned(main);
            main?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertPauseStopsOnlyTheOpenedJob()
    {
        Window? main = null;
        try
        {
            var first = Job("https://one.example/one.bin", @"D:\one\one.bin", DownloadState.Downloading, 200, 20);
            var second = Job("https://two.example/two.bin", @"D:\two\two.bin", DownloadState.Downloading, 200, 40);
            var repository = new MemoryRepository(
                (first, [new Segment(first.Id, 0, 99, received: 20, state: SegmentState.Active)]),
                (second, [new Segment(second.Id, 0, 99, received: 40, state: SegmentState.Active)]));
            var viewModel = new MainViewModel(repository, coordinator: new DownloadCoordinator(repository));
            var firstItem = Assert.Single(viewModel.Jobs, item => item.Id == first.Id);
            var secondItem = Assert.Single(viewModel.Jobs, item => item.Id == second.Id);
            viewModel.SelectedItem = firstItem;
            firstItem.IsChecked = true;

            main = new MainWindow(viewModel);
            main.Show();
            PumpDispatcher();
            var list = FindDescendant<ListView>(main);
            var grid = FindDescendant<DownloadGridView>(main);
            Assert.NotNull(list);
            Assert.NotNull(grid);
            var details = OpenByDoubleClick(main, grid, list, secondItem);

            RunCommand(FindById<Button>(details, "details-pause"));
            PumpDispatcher();

            Assert.True(details.IsVisible);
            Assert.Equal(DownloadState.Downloading, firstItem.State);
            Assert.Equal(DownloadState.Paused, secondItem.State);
            Assert.Equal(DownloadState.Downloading, repository.GetById(first.Id)!.Value.Job.State);
            Assert.Equal(DownloadState.Paused, repository.GetById(second.Id)!.Value.Job.State);
            Assert.Equal(2, viewModel.Jobs.Count);
            Assert.Empty(repository.Removed);
        }
        finally
        {
            CloseOwned(main);
            main?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertLimiterAndCompletionStayDisabled()
    {
        Window? main = null;
        try
        {
            var job = Job("https://opts.example/opts.bin", @"D:\opts\opts.bin", DownloadState.Downloading, 80, 10);
            var repository = new MemoryRepository((job, []));
            var viewModel = new MainViewModel(repository, coordinator: new DownloadCoordinator(repository));
            var item = Assert.Single(viewModel.Jobs);

            main = new MainWindow(viewModel);
            main.Show();
            PumpDispatcher();
            var list = FindDescendant<ListView>(main);
            var grid = FindDescendant<DownloadGridView>(main);
            Assert.NotNull(list);
            Assert.NotNull(grid);
            var details = OpenByDoubleClick(main, grid, list, item);
            var model = Assert.IsType<DownloadDetailsViewModel>(details.DataContext);

            Assert.True(FindById<Button>(details, "details-tab-limiter").IsEnabled);
            Assert.True(FindById<Button>(details, "details-tab-completion").IsEnabled);
            AssertDisabled(FindById<CheckBox>(details, "details-limiter-enable"));
            AssertDisabled(FindById<CheckBox>(details, "details-completion-notify"));
            AssertDisabled(FindById<CheckBox>(details, "details-completion-folder"));
            AssertDisabled(FindById<CheckBox>(details, "details-completion-shutdown"));
            var limit = FindById<TextBox>(details, "details-limiter-value");
            Assert.False(limit.IsEnabled);
            Assert.True(string.IsNullOrEmpty(limit.Text));

            RunCommand(FindById<Button>(details, "details-tab-limiter"));
            PumpDispatcher();
            details.UpdateLayout();
            Assert.Equal(DetailsTab.Limiter, model.SelectedTab);
            Assert.Equal(Visibility.Visible, FindById<StackPanel>(details, "details-panel-limiter").Visibility);
            AssertDisabled(FindById<CheckBox>(details, "details-limiter-enable"));
            Assert.False(limit.IsEnabled);
            Assert.True(string.IsNullOrEmpty(limit.Text));

            RunCommand(FindById<Button>(details, "details-tab-completion"));
            PumpDispatcher();
            details.UpdateLayout();
            Assert.Equal(DetailsTab.Completion, model.SelectedTab);
            Assert.Equal(Visibility.Visible, FindById<StackPanel>(details, "details-panel-completion").Visibility);
            AssertDisabled(FindById<CheckBox>(details, "details-completion-notify"));
            Assert.False(FindById<CheckBox>(details, "details-completion-notify").IsChecked);

            Assert.Equal(DownloadState.Downloading, item.State);
            Assert.Equal(job.Url, repository.GetById(job.Id)!.Value.Job.Url);
            Assert.Empty(repository.Removed);
        }
        finally
        {
            CloseOwned(main);
            main?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertDisabled(CheckBox box)
    {
        Assert.False(box.IsEnabled);
        Assert.False(box.IsChecked);
    }

    private static DownloadDetailsWindow OpenByDoubleClick(
        Window main,
        DownloadGridView grid,
        ListView list,
        DownloadItemViewModel item)
    {
        var row = Container(list, item);
        var name = VisualChild<TextBlock>(row, block => block.Text == item.FileName);
        grid.OpenFromClickSource(name);
        PumpDispatcher();
        var details = main.OwnedWindows.OfType<DownloadDetailsWindow>().Single(window => window.JobId == item.Id);
        details.UpdateLayout();
        return details;
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void RunCommand(Button button)
    {
        Assert.NotNull(button.Command);
        Assert.True(button.Command.CanExecute(null));
        button.Command.Execute(null);
    }

    private static void AssertRatio(FrameworkElement fill, double ratio)
    {
        var grid = Assert.IsType<Grid>(VisualTreeHelper.GetParent(fill));
        Assert.True(grid.ActualWidth > 0, "The progress bar was not measured.");
        var expected = grid.ActualWidth * ratio;
        Assert.InRange(fill.ActualWidth, expected - 2, expected + 2);
    }

    private static List<Border> FindTagged(DependencyObject root, string tag)
    {
        var found = new List<Border>();
        CollectTagged(root, tag, found);
        return found;
    }

    private static void CollectTagged(DependencyObject root, string tag, List<Border> found)
    {
        if (root is Border border && Equals(border.Tag, tag))
        {
            found.Add(border);
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            CollectTagged(VisualTreeHelper.GetChild(root, index), tag, found);
        }
    }

    private static T FindById<T>(DependencyObject root, string id)
        where T : DependencyObject
    {
        var found = FindVisual(root, element => element is T && AutomationProperties.GetAutomationId(element) == id);
        return Assert.IsType<T>(found);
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

    private static void CloseOwned(Window? main)
    {
        if (main is null)
        {
            return;
        }

        foreach (Window owned in main.OwnedWindows.Cast<Window>().ToList())
        {
            owned.Close();
        }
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

    private static DownloadJob Job(string url, string finalPath, DownloadState state, long total, long received)
    {
        return new DownloadJob(
            Guid.NewGuid(),
            url,
            finalPath + ".part",
            finalPath,
            DownloadProtocol.Https,
            state,
            total,
            received);
    }

    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, DownloadJob> _jobs = [];
        private readonly Dictionary<Guid, Segment[]> _segments = [];

        public MemoryRepository(params (DownloadJob Job, Segment[] Segments)[] rows)
        {
            foreach (var (job, segments) in rows)
            {
                _jobs[job.Id] = job;
                _segments[job.Id] = segments;
            }
        }

        public List<Guid> Removed { get; } = [];

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            _jobs[job.Id] = job;
            _segments[job.Id] = segments.ToArray();
        }

        public void Remove(Guid id)
        {
            Removed.Add(id);
            _jobs.Remove(id);
            _segments.Remove(id);
        }

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
        {
            if (!_jobs.TryGetValue(id, out var job))
            {
                return null;
            }

            return (job, _segments.TryGetValue(id, out var segments) ? segments : []);
        }

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => _jobs.Values.Where(job => job.State == state).ToList();

        public IReadOnlyList<DownloadJob> List() => _jobs.Values.ToList();
    }
}
