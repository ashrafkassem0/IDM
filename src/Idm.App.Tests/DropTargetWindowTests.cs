using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.Themes;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Idm.Infrastructure.Ipc;
using Xunit;

namespace Idm.App.Tests;

public sealed class DropTargetWindowTests
{
    [Fact]
    public void ValidLineAndEmptyLineDroppedOnTheMainWindowCreateOneTask()
    {
        RunOnSta(() => AssertOneDroppedTask(onMainWindow: true));
    }

    [Fact]
    public void ValidLineAndEmptyLineDroppedOnTheDropTargetCreateOneTask()
    {
        RunOnSta(() => AssertOneDroppedTask(onMainWindow: false));
    }

    [Fact]
    public void ARejectedLineDoesNotCancelTheOtherDroppedUrls()
    {
        RunOnSta(AssertRejectedLineKeepsTheOtherUrls);
    }

    [Fact(Timeout = 60_000)]
    public async Task HidingTheDropTargetDoesNotStopThePipeOrTheEngine()
    {
        var pipeName = "Idm.Test." + Guid.NewGuid().ToString("N");
        Assert.NotEqual(PipeServer.DefaultPipeName, pipeName);
        await using var server = new PipeServer(pipeName);
        var run = server.RunAsync();
        var engine = new RecordingEngine();
        try
        {
            await server.WaitUntilListeningAsync().WaitAsync(TimeSpan.FromSeconds(5));
            RunOnSta(() => HideFromTheMenu(server, engine));
            Assert.True(engine.IsRunning);
            Assert.Equal(0, engine.StopCalls);
            Assert.Equal(0, engine.CancelCalls);
            Assert.Equal(0, engine.DisposeCalls);

            var reply = await new PipeClient(pipeName, TimeSpan.FromSeconds(5)).PingAsync();
            Assert.True(reply.Responded);
            Assert.True(reply.Ok);
        }
        finally
        {
            await server.DisposeAsync();
            try
            {
                await run;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static void AssertOneDroppedTask(bool onMainWindow)
    {
        var repository = new MemoryRepository();
        var root = Path.Combine(Path.GetTempPath(), "idm-drop-" + Guid.NewGuid().ToString("N"));
        var general = new Category(
            Guid.NewGuid(),
            "General",
            [],
            Path.Combine(root, "General"),
            rememberLastFolder: false);
        var main = new MainViewModel(
            repository,
            [general],
            coordinator: new DownloadCoordinator(repository),
            silentMode: true);
        var data = new DataObject(DataFormats.UnicodeText, "https://example.com/a.bin\n\n");
        Window window;
        DropIntakeResult result;
        if (onMainWindow)
        {
            var mainWindow = new MainWindow(main)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
            };
            window = mainWindow;
            mainWindow.Show();
            PumpDispatcher();
            Assert.True(mainWindow.AllowDrop);
            result = mainWindow.AcceptTextDrop(data);
        }
        else
        {
            var target = new DropTargetWindow(main)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
            };
            window = target;
            target.Show();
            PumpDispatcher();
            Assert.True(target.AllowDrop);
            Assert.Equal(FlowDirection.RightToLeft, target.FlowDirection);
            Assert.Equal("هدف الإفلات", target.Title);
            Assert.Contains("أفلت الرابط هنا", string.Join("\n", FindBlockTexts(target)), StringComparison.Ordinal);
            result = target.AcceptTextDrop(data);
        }

        try
        {
            Assert.Single(result.Lines);
            var intent = Assert.Single(result.Accepted);
            Assert.Equal(IntentSource.DragDrop, intent.Source);
            Assert.Equal("https://example.com/a.bin", intent.Url);
            var job = Assert.Single(repository.List());
            Assert.Equal("https://example.com/a.bin", job.Url);
            Assert.Equal(DownloadProtocol.Https, job.Protocol);
            Assert.Equal(general.Id, job.CategoryId);
            Assert.Equal(job.Id, Assert.Single(main.Jobs).Id);
        }
        finally
        {
            if (window is DropTargetWindow target)
            {
                target.ForceClose();
            }
            else
            {
                window.Close();
            }
        }
    }

    private static void AssertRejectedLineKeepsTheOtherUrls()
    {
        var repository = new MemoryRepository();
        var root = Path.Combine(Path.GetTempPath(), "idm-drop-" + Guid.NewGuid().ToString("N"));
        var general = new Category(
            Guid.NewGuid(),
            "General",
            [],
            Path.Combine(root, "General"),
            rememberLastFolder: false);
        var main = new MainViewModel(
            repository,
            [general],
            coordinator: new DownloadCoordinator(repository),
            silentMode: true);
        var target = new DropTargetWindow(main)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
        };
        try
        {
            target.Show();
            PumpDispatcher();
            var result = target.AcceptTextDrop(new DataObject(
                DataFormats.UnicodeText,
                "https://example.com/a.bin\njavascript:alert(1)\nhttps://example.com/b.bin"));

            Assert.Equal(3, result.Lines.Count);
            Assert.False(result.Lines[1].Succeeded);
            var accepted = result.Accepted;
            Assert.Equal(2, accepted.Count);
            Assert.All(accepted, intent => Assert.Equal(IntentSource.DragDrop, intent.Source));
            Assert.Equal("https://example.com/a.bin", accepted[0].Url);
            Assert.Equal("https://example.com/b.bin", accepted[1].Url);

            var jobs = repository.List();
            Assert.Equal(2, jobs.Count);
            Assert.Equal("https://example.com/a.bin", jobs[0].Url);
            Assert.Equal("https://example.com/b.bin", jobs[1].Url);
            Assert.DoesNotContain(jobs, job => job.Url.Contains("javascript", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, main.Jobs.Count);
        }
        finally
        {
            target.ForceClose();
        }
    }

    private static void HideFromTheMenu(PipeServer pipe, RecordingEngine engine)
    {
        var window = new MainWindow(new MainViewModel(new MemoryRepository()))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
        };
        window.AttachHost(engine, pipe);
        try
        {
            window.Show();
            PumpDispatcher();
            Assert.Equal("المهام", RequireMenu(window, "المهام").Header);
            var show = RequireMenu(window, "إظهار هدف الإفلات");

            show.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, show));
            PumpDispatcher();
            var target = window.DropTarget;
            Assert.NotNull(target);
            Assert.True(target.IsVisible);
            Assert.Equal("هدف الإفلات", target.Title);
            Assert.True(target.AllowDrop);
            Assert.True(engine.IsRunning);

            target.Close();
            PumpDispatcher();
            Assert.False(target.IsVisible);
            Assert.True(engine.IsRunning);
            Assert.Equal(0, engine.StopCalls);
            Assert.Equal(0, engine.CancelCalls);
            Assert.Equal(0, engine.DisposeCalls);

            show.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, show));
            PumpDispatcher();
            Assert.True(target.IsVisible);
            Assert.Same(target, window.DropTarget);
            Assert.True(engine.IsRunning);
            Assert.Equal(0, engine.StopCalls);
            Assert.Equal(0, engine.CancelCalls);
            Assert.Equal(0, engine.DisposeCalls);
        }
        finally
        {
            window.Close();
            PumpDispatcher();
        }
    }

    private static MenuItem RequireMenu(DependencyObject root, string header)
    {
        var match = FindMenuItem(root, header);
        Assert.NotNull(match);
        return match;
    }

    private static MenuItem? FindMenuItem(DependencyObject root, string header)
    {
        if (root is MenuItem self && Equals(self.Header, header))
        {
            return self;
        }

        if (root is ItemsControl items)
        {
            foreach (var item in items.Items)
            {
                if (item is DependencyObject node)
                {
                    var nested = FindMenuItem(node, header);
                    if (nested is not null)
                    {
                        return nested;
                    }
                }
            }
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject node)
            {
                var nested = FindMenuItem(node, header);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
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

    private sealed class RecordingEngine : IRunningTransfer
    {
        public int StopCalls { get; private set; }

        public int CancelCalls { get; private set; }

        public int DisposeCalls { get; private set; }

        public bool IsRunning { get; private set; } = true;

        public void Stop()
        {
            StopCalls++;
            IsRunning = false;
        }

        public void Cancel()
        {
            CancelCalls++;
            IsRunning = false;
        }

        public void Dispose()
        {
            DisposeCalls++;
            IsRunning = false;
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
