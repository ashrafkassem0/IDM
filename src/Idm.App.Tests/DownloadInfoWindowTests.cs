using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Idm.Domain.Queues;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.App.Tests;

public sealed class DownloadInfoWindowTests : IDisposable
{
    private readonly string _directory;

    public DownloadInfoWindowTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-file-info-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ChangingTheSelectedCategoryUpdatesTheSuggestedFolder()
    {
        var root = Path.Combine(_directory, "folders");
        var categories = Categories(root);
        var address = "https://files.example/reports/quarter.zip";
        var viewModel = new DownloadInfoViewModel(
            address,
            categories,
            new UnusedRepository(),
            new UnusedCoordinator(),
            startWhileDialogIsOpen: false);

        var matched = CategoryMatcher.Match(categories, address);
        Assert.Equal(categories[0].Id, matched.Id);
        Assert.Equal(categories[0].Folder, viewModel.SuggestedFolder);
        Assert.Equal("quarter.zip", viewModel.FileName);

        viewModel.SelectedCategory = categories[1];

        Assert.Equal(categories[1].Folder, viewModel.SuggestedFolder);
        Assert.Equal(categories[1].Id, viewModel.SelectedCategory?.Id);
    }

    [Fact]
    public void PageTitleFromAVideoIntentStaysEditableInTheFileInfoDialog()
    {
        var intent = VideoIntentFactory.Create(
            "https://cdn.example/high.mp4",
            "https://example.com/watch",
            pageTitle: "Lecture 3");
        var viewModel = new DownloadInfoViewModel(
            intent.Url,
            Categories(Path.Combine(_directory, "video")),
            new UnusedRepository(),
            new UnusedCoordinator(),
            suggestedFileName: intent.SuggestedFileName,
            source: intent.Source,
            startWhileDialogIsOpen: false);

        Assert.Equal(IntentSource.VideoPanel, intent.Source);
        Assert.Equal("https://cdn.example/high.mp4", viewModel.Address);
        Assert.Equal("Lecture 3", viewModel.FileName);

        viewModel.FileName = "my-clip.mp4";

        Assert.Equal("my-clip.mp4", viewModel.FileName);
    }

    [Fact]
    public void CancelRemovesTheDownloadRowAndKeepsTheFinishedFile()
    {
        var path = DatabasePath("cancel.db");
        var root = Path.Combine(_directory, "cancel");
        var categories = Categories(root);
        Directory.CreateDirectory(categories[0].Folder);
        Guid id;
        string finalPath;

        using (var database = new IdmDb(path))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            var coordinator = new DownloadCoordinator(repository);
            var viewModel = new DownloadInfoViewModel(
                "https://files.example/bundle.zip",
                categories,
                repository,
                coordinator,
                startWhileDialogIsOpen: true);

            viewModel.Open();
            var job = viewModel.Job;
            Assert.NotNull(job);
            id = job.Id;
            finalPath = job.FinalPath;
            var tempPath = job.TempPath;
            Assert.Equal(DownloadState.Resolving, job.State);
            Assert.NotEqual(finalPath, tempPath, StringComparer.OrdinalIgnoreCase);
            Assert.NotNull(repository.GetById(id));

            File.WriteAllBytes(finalPath, [1, 2, 3, 4]);
            File.WriteAllBytes(tempPath, [9]);

            viewModel.Cancel();

            Assert.False(viewModel.JobKept);
            Assert.Null(repository.GetById(id));
            Assert.True(File.Exists(finalPath));
            Assert.False(File.Exists(tempPath));
        }

        AssertNoDownloadRow(path, id);
        Assert.True(File.Exists(finalPath));
    }

    [Fact]
    public void DownloadLaterStoresTheSelectedQueueWhenThePickerIsEnabled()
    {
        var path = DatabasePath("later-queue.db");
        var root = Path.Combine(_directory, "later-queue");
        var categories = Categories(root);
        var main = DownloadQueue.Main(Guid.NewGuid(), "Main", parallelFiles: 1);
        var extra = DownloadQueue.Main(Guid.NewGuid(), "Later", parallelFiles: 2);

        using var database = new IdmDb(path);
        IDownloadRepository repository = new SqliteDownloadRepository(database);
        var viewModel = new DownloadInfoViewModel(
            "https://files.example/notes.pdf",
            categories,
            repository,
            new DownloadCoordinator(repository),
            queues: [main, extra],
            startWhileDialogIsOpen: true,
            queuePickerEnabled: true);

        viewModel.Open();
        Assert.Equal(DownloadState.Resolving, viewModel.Job?.State);
        viewModel.SelectedQueue = extra;
        viewModel.DownloadLater();

        var stored = repository.GetById(viewModel.Job!.Id);
        Assert.NotNull(stored);
        Assert.Equal(DownloadState.Queued, stored.Value.Job.State);
        Assert.Equal(extra.Id, stored.Value.Job.QueueId);
        Assert.True(viewModel.JobKept);
    }

    [Fact]
    public void DownloadLaterWithoutThePickerQueuesWithoutAQueue()
    {
        var path = DatabasePath("later-plain.db");
        var root = Path.Combine(_directory, "later-plain");
        var categories = Categories(root);
        var queue = DownloadQueue.Main(Guid.NewGuid(), "Main", parallelFiles: 1);

        using var database = new IdmDb(path);
        IDownloadRepository repository = new SqliteDownloadRepository(database);
        var viewModel = new DownloadInfoViewModel(
            "https://files.example/notes.pdf",
            categories,
            repository,
            new DownloadCoordinator(repository),
            queues: [queue],
            startWhileDialogIsOpen: false,
            queuePickerEnabled: false);

        viewModel.SelectedQueue = queue;
        viewModel.Open();
        Assert.Equal(DownloadState.Created, viewModel.Job?.State);
        viewModel.DownloadLater();

        var stored = repository.GetById(viewModel.Job!.Id);
        Assert.NotNull(stored);
        Assert.Equal(DownloadState.Queued, stored.Value.Job.State);
        Assert.Null(stored.Value.Job.QueueId);
    }

    [Fact]
    public void WindowShowsTheSuggestionAndClosingCancelsTheRow()
    {
        RunOnSta(ShowSuggestionThenClose);
    }

    [Fact]
    public void AddWithoutAGeneralCategoryLeavesTheMainWindowAlone()
    {
        RunOnSta(AddWithoutGeneral);
    }

    private void ShowSuggestionThenClose()
    {
        var path = DatabasePath("window.db");
        var root = Path.Combine(_directory, "window");
        var categories = Categories(root);
        Directory.CreateDirectory(categories[0].Folder);
        try
        {
            using var database = new IdmDb(path);
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            var viewModel = new DownloadInfoViewModel(
                "https://files.example/bundle.zip",
                categories,
                repository,
                new DownloadCoordinator(repository),
                description: "Quarter bundle",
                startWhileDialogIsOpen: true);
            var window = new DownloadInfoWindow(viewModel);
            window.Show();
            PumpDispatcher();

            Assert.Equal(FlowDirection.RightToLeft, window.FlowDirection);
            Assert.Equal("معلومات ملف التحميل", window.Title);
            var labels = FindBlockTexts(window);
            Assert.Contains("العنوان", labels);
            Assert.Contains("اسم الملف", labels);
            Assert.Contains("الوصف", labels);
            Assert.Contains("التصنيف", labels);
            Assert.Contains("المجلد", labels);
            Assert.Contains("الطابور", labels);

            var boxes = FindTextBoxes(window);
            Assert.Equal("https://files.example/bundle.zip", boxes[0].Text);
            Assert.Equal("bundle.zip", boxes[1].Text);
            Assert.Equal("Quarter bundle", boxes[2].Text);
            Assert.Equal(categories[0].Folder, boxes[3].Text);
            Assert.NotNull(FindButton(window, "بدء")?.Command);
            Assert.NotNull(FindButton(window, "تحميل لاحقاً")?.Command);
            Assert.NotNull(FindButton(window, "إلغاء"));

            var job = viewModel.Job;
            Assert.NotNull(job);
            Assert.Equal(DownloadState.Resolving, job.State);
            File.WriteAllBytes(job.FinalPath, [7, 7]);
            File.WriteAllBytes(job.TempPath, [8]);

            viewModel.SelectedCategory = categories[1];
            PumpDispatcher();
            Assert.Equal(categories[1].Folder, boxes[3].Text);

            var id = job.Id;
            window.Close();
            PumpDispatcher();

            Assert.Null(repository.GetById(id));
            Assert.True(File.Exists(job.FinalPath));
            Assert.False(File.Exists(job.TempPath));
        }
        finally
        {
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private void AddWithoutGeneral()
    {
        var path = DatabasePath("add-main.db");
        MainWindow? window = null;
        try
        {
            using var database = new IdmDb(path);
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            var music = new Category(
                Guid.NewGuid(),
                "Music",
                ["mp3"],
                Path.Combine(_directory, "Music"),
                rememberLastFolder: false);
            var viewModel = new MainViewModel(repository, [music]);
            Assert.False(viewModel.CanShowDownloadInfo);

            window = new MainWindow(viewModel);
            window.Show();
            PumpDispatcher();
            Assert.NotNull(viewModel.Commands.ShowFileInfo);

            viewModel.Commands.Add.Execute(null);
            PumpDispatcher();

            Assert.Empty(repository.List());
            Assert.True(window.IsVisible);
            window.Close();
        }
        finally
        {
            window?.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private void AssertNoDownloadRow(string path, Guid id)
    {
        SqliteConnection.ClearAllPools();
        using var database = new IdmDb(path);
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Downloads WHERE Id = $id;";
        command.Parameters.Add("$id", SqliteType.Text).Value = id.ToString("D", CultureInfo.InvariantCulture);
        var count = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        Assert.Equal(0L, count);
    }

    private string DatabasePath(string fileName) => Path.Combine(_directory, fileName);

    private static Category[] Categories(string root)
    {
        return
        [
            new Category(Guid.NewGuid(), "Compressed", ["zip"], Path.Combine(root, "Compressed"), false),
            new Category(Guid.NewGuid(), "Documents", ["pdf"], Path.Combine(root, "Documents"), false),
            new Category(Guid.NewGuid(), "General", [], Path.Combine(root, "General"), false),
        ];
    }

    private static List<string> FindBlockTexts(DependencyObject root)
    {
        var texts = new List<string>();
        CollectBlocks(root, texts);
        return texts;
    }

    private static void CollectBlocks(DependencyObject root, List<string> texts)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock block)
            {
                texts.Add(block.Text);
            }

            if (child is DependencyObject node)
            {
                CollectBlocks(node, texts);
            }
        }
    }

    private static List<TextBox> FindTextBoxes(DependencyObject root)
    {
        var boxes = new List<TextBox>();
        Collect(root, boxes);
        return boxes;
    }

    private static void Collect(DependencyObject root, List<TextBox> boxes)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBox box)
            {
                boxes.Add(box);
            }

            if (child is DependencyObject node)
            {
                Collect(node, boxes);
            }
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

    private sealed class UnusedRepository : IDownloadRepository
    {
        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List()
            => throw new NotSupportedException();

        public void Remove(Guid id) => throw new NotSupportedException();
    }

    private sealed class UnusedCoordinator : IDownloadCoordinator
    {
        public void AddJob() => throw new NotSupportedException();

        public DownloadState StartJob(DownloadJob job) => throw new NotSupportedException();

        public DownloadState StopJob(DownloadJob job) => throw new NotSupportedException();

        public void StopQueue(Guid queueId) => throw new NotSupportedException();

        public bool IsCompletionSuppressed(Guid queueId) => throw new NotSupportedException();

        public void DeleteJob(DownloadJob job) => throw new NotSupportedException();
    }
}
