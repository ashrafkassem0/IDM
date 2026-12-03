using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;
using Xunit;

namespace Idm.App.Tests;

public sealed class CategoryTreeTests
{
    [Fact]
    public void QueueIconIsComputedFromKindModeAndStartAt()
    {
        var start = new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero);
        var main = DownloadQueue.Main(Guid.NewGuid(), "Download", parallelFiles: 2);
        var scheduledMain = DownloadQueue.Main(Guid.NewGuid(), "Scheduled", parallelFiles: 2, startAt: start);
        var extra = DownloadQueue.Additional(Guid.NewGuid(), "Extra", QueueMode.Download, parallelFiles: 1);
        var sync = DownloadQueue.Additional(Guid.NewGuid(), "Sync", QueueMode.Sync, parallelFiles: 1, startAt: start);
        var syncNow = DownloadQueue.Additional(Guid.NewGuid(), "Sync now", QueueMode.Sync, parallelFiles: 1);

        AssertIcon(QueueIcon.From(main), yellow: true, green: false, threeFiles: true, twoFiles: false, clock: false, "أصفر، ثلاثة ملفات");
        AssertIcon(QueueIcon.From(scheduledMain), yellow: true, green: false, threeFiles: true, twoFiles: false, clock: true, "أصفر، ثلاثة ملفات، ساعة");
        AssertIcon(QueueIcon.From(extra), yellow: true, green: false, threeFiles: false, twoFiles: true, clock: false, "أصفر، ملفان");
        AssertIcon(QueueIcon.From(sync), yellow: false, green: true, threeFiles: false, twoFiles: true, clock: true, "أخضر، ملفان، ساعة");
        AssertIcon(QueueIcon.From(syncNow), yellow: false, green: true, threeFiles: false, twoFiles: true, clock: false, "أخضر، ملفان");
        Assert.Equal("", QueueIcon.None.Description);

        var unqueued = new DownloadItemViewModel(
            new DownloadJob(Guid.NewGuid(), "https://example.com/none.bin", "none.part", "none.bin", DownloadProtocol.Http),
            queue: null);
        Assert.Equal(QueueIcon.None, unqueued.QueueIcon);
        Assert.Equal("", unqueued.QueueIconDescription);

        Assert.DoesNotContain(
            typeof(DownloadJob).GetProperties(BindingFlags.Instance | BindingFlags.Public),
            property => property.Name.Contains("icon", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SyncQueueJobIsHiddenWhenDownloadQueueIsSelected()
    {
        RunOnSta(FilterByTheSelectedQueue);
    }

    private static void FilterByTheSelectedQueue()
    {
        Window? window = null;
        try
        {
            var documents = new Category(
                Guid.Parse("10000000-0000-0000-0000-000000000001"),
                "Documents",
                ["pdf"],
                @"D:\Downloads\Documents",
                rememberLastFolder: false);
            var music = new Category(
                Guid.Parse("10000000-0000-0000-0000-000000000002"),
                "Music",
                ["mp3"],
                @"D:\Downloads\Music",
                rememberLastFolder: false);
            var downloadQueue = DownloadQueue.Main(
                Guid.Parse("20000000-0000-0000-0000-000000000001"),
                "Download",
                parallelFiles: 2);
            var syncQueue = DownloadQueue.Additional(
                Guid.Parse("20000000-0000-0000-0000-000000000002"),
                "Sync",
                QueueMode.Sync,
                parallelFiles: 1,
                startAt: new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero));

            var downloadJob = Job("30000000-0000-0000-0000-000000000001", "https://example.com/a.pdf", downloadQueue.Id, documents.Id);
            var syncJob = Job("30000000-0000-0000-0000-000000000002", "https://example.com/b.mp3", syncQueue.Id, music.Id);
            var syncInDocuments = Job("30000000-0000-0000-0000-000000000003", "https://example.com/c.pdf", syncQueue.Id, documents.Id);

            var viewModel = new MainViewModel(
                new ListingRepository([downloadJob, syncJob, syncInDocuments]),
                [documents, music],
                [downloadQueue, syncQueue]);

            Assert.Collection(
                viewModel.Tree,
                node => AssertNode(node, TreeNodeKind.Category, documents.Id, "Documents", children: false),
                node => AssertNode(node, TreeNodeKind.Category, music.Id, "Music", children: false),
                node => AssertNode(node, TreeNodeKind.Queue, downloadQueue.Id, "Download", children: false),
                node => AssertNode(node, TreeNodeKind.Queue, syncQueue.Id, "Sync", children: false),
                node => AssertNode(node, TreeNodeKind.GrabberProjects, null, "مشاريع الجالب", children: true));

            var downloadItem = Assert.Single(viewModel.Jobs, item => item.Id == downloadJob.Id);
            var syncItem = Assert.Single(viewModel.Jobs, item => item.Id == syncJob.Id);
            Assert.Equal(QueueIcon.From(downloadQueue), downloadItem.QueueIcon);
            Assert.Equal("أصفر، ثلاثة ملفات", downloadItem.QueueIconDescription);
            Assert.Equal(QueueIcon.From(syncQueue), syncItem.QueueIcon);
            Assert.Equal("أخضر، ملفان، ساعة", syncItem.QueueIconDescription);

            var visible = CollectionViewSource.GetDefaultView(viewModel.Jobs);
            viewModel.SelectedNode = viewModel.Tree[2];
            var onlyDownload = Assert.Single(visible.Cast<DownloadItemViewModel>());
            Assert.Equal(downloadJob.Id, onlyDownload.Id);
            Assert.DoesNotContain(visible.Cast<DownloadItemViewModel>(), item => item.Id == syncJob.Id);
            Assert.DoesNotContain(visible.Cast<DownloadItemViewModel>(), item => item.Id == syncInDocuments.Id);
            Assert.Contains(viewModel.Jobs, item => item.Id == syncJob.Id);

            viewModel.SelectedNode = viewModel.Tree[0];
            var inDocuments = visible.Cast<DownloadItemViewModel>().Select(item => item.Id).ToList();
            Assert.Equal([downloadJob.Id, syncInDocuments.Id], inDocuments);
            Assert.DoesNotContain(syncJob.Id, inDocuments);

            viewModel.SelectedNode = null;
            Assert.Equal(3, visible.Cast<DownloadItemViewModel>().Count());

            window = new MainWindow(viewModel);
            window.Show();
            PumpDispatcher();

            var list = FindDescendant<ListView>(window);
            Assert.NotNull(list);
            var grid = Assert.IsType<GridView>(list.View);
            var queueColumn = Assert.Single(grid.Columns, column => Equals(column.Header, "الطابور"));
            var binding = Assert.IsType<Binding>(queueColumn.DisplayMemberBinding);
            Assert.Equal(nameof(DownloadItemViewModel.QueueIconDescription), binding.Path.Path);

            var tree = FindDescendant<TreeView>(window);
            Assert.NotNull(tree);
            Select(tree, viewModel.Tree[2]);
            PumpDispatcher();

            var shown = Assert.Single(list.Items.Cast<DownloadItemViewModel>());
            Assert.Equal(downloadJob.Id, shown.Id);
            Assert.DoesNotContain(list.Items.Cast<DownloadItemViewModel>(), item => item.QueueId == syncQueue.Id);
            window.Close();
        }
        finally
        {
            window?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void AssertIcon(
        QueueIcon icon,
        bool yellow,
        bool green,
        bool threeFiles,
        bool twoFiles,
        bool clock,
        string description)
    {
        Assert.Equal(yellow, icon.IsYellow);
        Assert.Equal(green, icon.IsGreen);
        Assert.Equal(threeFiles, icon.ThreeFiles);
        Assert.Equal(twoFiles, icon.TwoFiles);
        Assert.Equal(clock, icon.HasClock);
        Assert.Equal(description, icon.Description);
    }

    private static void AssertNode(TreeNodeViewModel node, TreeNodeKind kind, Guid? id, string title, bool children)
    {
        Assert.Equal(kind, node.Kind);
        Assert.Equal(id, node.Id);
        Assert.Equal(title, node.Title);
        if (children)
        {
            Assert.NotNull(node.Children);
            Assert.Empty(node.Children);
            return;
        }

        Assert.Null(node.Children);
    }

    private static DownloadJob Job(string id, string url, Guid queueId, Guid categoryId)
    {
        return new DownloadJob(
            Guid.Parse(id),
            url,
            "file.part",
            "file.bin",
            DownloadProtocol.Https,
            queueId: queueId,
            categoryId: categoryId);
    }

    private static void Select(TreeView tree, TreeNodeViewModel node)
    {
        tree.UpdateLayout();
        var container = tree.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
        Assert.NotNull(container);
        container.IsSelected = true;
        tree.UpdateLayout();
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

    private sealed class ListingRepository : IDownloadRepository
    {
        private readonly IReadOnlyList<DownloadJob> _jobs;

        public ListingRepository(IReadOnlyList<DownloadJob> jobs)
        {
            _jobs = jobs;
        }

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List() => _jobs;

        public void Remove(Guid id) => throw new NotSupportedException();
    }
}
