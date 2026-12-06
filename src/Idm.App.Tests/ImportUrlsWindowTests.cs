using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Idm.App.Resources;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;
using Xunit;

namespace Idm.App.Tests;

public sealed class ImportUrlsWindowTests
{
    [Fact]
    public void CancellingTheImportWindowWritesNoDownloadTasks()
    {
        RunOnSta(() =>
        {
            var (host, main, repository) = OpenHost();
            var import = main.CreateTextImport(
            [
                "https://example.com/a.bin",
                "https://example.com/b.bin",
            ]);
            var review = new ImportUrlsWindow(import)
            {
                Owner = host,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
            };
            try
            {
                review.Show();
                PumpDispatcher();

                Assert.Equal(FlowDirection.RightToLeft, review.FlowDirection);
                Assert.Equal("استيراد من ملف نصي", review.Title);
                Assert.Contains("راجع العناوين", string.Join("\n", FindBlockTexts(review)), StringComparison.Ordinal);
                Assert.Equal("استيراد", RequireMenu(host, "استيراد").Header);
                Assert.Equal("من ملف نصي", RequireMenu(host, "من ملف نصي").Header);
                var cancel = FindButton(review, UiText.Get("Dialog.Cancel"));
                Assert.NotNull(cancel);
                Assert.Equal("إلغاء", cancel.Content);
                var command = cancel.Command;
                Assert.NotNull(command);
                command.Execute(null);
                PumpDispatcher();

                Assert.False(import.Confirmed);
                Assert.Empty(import.ConfirmedAddresses);
                Assert.False(review.IsVisible);
                host.ApplyTextImport(import);
                Assert.Empty(repository.List());
                Assert.Empty(main.Jobs);
            }
            finally
            {
                Close(review);
                Close(host);
            }
        });
    }

    [Fact]
    public void EditingOrDeletingALineThenConfirmingCreatesOnlyTheKeptUrl()
    {
        RunOnSta(() =>
        {
            var (host, main, repository) = OpenHost();
            var import = main.CreateTextImport(
            [
                "https://example.com/a.bin",
                "https://example.com/b.bin",
            ]);
            var review = new ImportUrlsWindow(import)
            {
                Owner = host,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
            };
            try
            {
                review.Show();
                PumpDispatcher();
                review.UpdateLayout();

                var boxes = FindTextBoxes(review);
                var deletes = FindButtons(review, UiText.Get("Import.Delete"));
                Assert.Equal(2, boxes.Count);
                Assert.Equal(2, deletes.Count);
                Assert.Equal("حذف", deletes[0].Content);
                boxes[0].Text = "  https://example.com/edited.bin  ";
                var delete = deletes[1].Command;
                Assert.NotNull(delete);
                delete.Execute(null);
                PumpDispatcher();

                Assert.Equal("  https://example.com/edited.bin  ", import.Lines[0].Address);
                var remaining = Assert.Single(import.Lines);
                Assert.Equal("  https://example.com/edited.bin  ", remaining.Address);
                var add = FindButton(review, UiText.Get("Import.Add"));
                Assert.NotNull(add);
                Assert.Equal("إضافة", add.Content);
                var confirm = add.Command;
                Assert.NotNull(confirm);
                confirm.Execute(null);
                PumpDispatcher();

                Assert.True(import.Confirmed);
                Assert.Equal(["https://example.com/edited.bin"], import.ConfirmedAddresses);
                Assert.Empty(repository.List());
                host.ApplyTextImport(import);

                var job = Assert.Single(repository.List());
                Assert.Equal("https://example.com/edited.bin", job.Url);
                Assert.Equal(DownloadProtocol.Https, job.Protocol);
                Assert.DoesNotContain(repository.List(), stored => stored.Url.Contains("b.bin", StringComparison.Ordinal));
                Assert.Equal(job.Id, Assert.Single(main.Jobs).Id);
            }
            finally
            {
                Close(review);
                Close(host);
            }
        });
    }

    [Fact]
    public void AReadFailureShowsTheMessageAndCreatesNoTasks()
    {
        RunOnSta(() =>
        {
            var (host, main, repository) = OpenHost();
            var path = Path.Combine(Path.GetTempPath(), "idm-import-bad-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllBytes(path, "https://example.com/a.bin "u8.ToArray().Concat([(byte)0xFF]).ToArray());

                var import = host.LoadTextImport(path);

                Assert.Null(import);
                Assert.Equal("تعذر قراءة الملف. لم تُضف أي مهمة.", UiText.Get("Import.ReadFailed"));
                Assert.Equal(UiText.Get("Import.ReadFailed"), host.ImportError);
                Assert.Empty(repository.List());
                Assert.Empty(main.Jobs);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                Close(host);
            }
        });
    }

    [Fact]
    public void ConfirmingABatchQueuesOnlyTheValidAddressesInTheChosenQueue()
    {
        RunOnSta(() =>
        {
            var mainQueue = DownloadQueue.Main(Guid.NewGuid(), "Main", parallelFiles: 1);
            var chosen = DownloadQueue.Additional(Guid.NewGuid(), "Night", QueueMode.Download, parallelFiles: 2);
            var (host, main, repository) = OpenHost([mainQueue, chosen]);
            var import = main.CreateTextImport(
            [
                "https://example.com/a.bin",
                "https://example.com/b.bin",
                "javascript:alert(1)",
                "https://example.com/c.bin",
            ]);
            var review = new ImportUrlsWindow(import)
            {
                Owner = host,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
            };
            try
            {
                review.Show();
                PumpDispatcher();
                review.UpdateLayout();

                Assert.Contains(UiText.Get("Dialog.Queue"), FindBlockTexts(review));
                var combo = Assert.Single(FindComboBoxes(review));
                Assert.Equal(Visibility.Visible, combo.Visibility);
                Assert.Equal(2, combo.Items.Count);
                combo.SelectedIndex = 1;
                combo.GetBindingExpression(ComboBox.SelectedItemProperty)?.UpdateSource();
                PumpDispatcher();

                Assert.Equal(chosen.Id, import.SelectedQueue?.Id);
                var add = FindButton(review, UiText.Get("Import.Add"));
                Assert.NotNull(add);
                var confirm = add.Command;
                Assert.NotNull(confirm);
                confirm.Execute(null);
                PumpDispatcher();

                Assert.True(import.Confirmed);
                host.ApplyTextImport(import);

                var jobs = repository.List();
                Assert.Equal(3, jobs.Count);
                Assert.Equal(3, main.Jobs.Count);
                Assert.All(jobs, job =>
                {
                    Assert.Equal(chosen.Id, job.QueueId);
                    Assert.Equal(DownloadState.Queued, job.State);
                    Assert.NotEqual(DownloadState.Downloading, job.State);
                });
                Assert.Empty(repository.ListByState(DownloadState.Downloading));
                Assert.DoesNotContain(jobs, job => job.Url.Contains("javascript", StringComparison.OrdinalIgnoreCase));
                var rejected = Assert.Single(host.LastImportBatch!.Rejected);
                Assert.Equal("javascript:alert(1)", rejected.Address);
                Assert.Contains("javascript:alert(1)", host.ImportReport, StringComparison.Ordinal);
                Assert.Contains(UiText.Get(AddDownloadErrors.SchemeNotAllowed), host.ImportReport, StringComparison.Ordinal);
                Assert.True(host.LastImportBatch.ImmediateStartRequested);
            }
            finally
            {
                Close(review);
                Close(host);
            }
        });
    }

    private static (MainWindow Host, MainViewModel Main, MemoryRepository Repository) OpenHost(
        IReadOnlyList<DownloadQueue>? queues = null)
    {
        var repository = new MemoryRepository();
        var root = Path.Combine(Path.GetTempPath(), "idm-import-" + Guid.NewGuid().ToString("N"));
        var general = new Category(
            Guid.NewGuid(),
            "General",
            [],
            Path.Combine(root, "General"),
            rememberLastFolder: false);
        var main = new MainViewModel(
            repository,
            [general],
            queues,
            coordinator: new DownloadCoordinator(repository),
            silentMode: true);
        var host = new MainWindow(main)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
        };
        host.Show();
        PumpDispatcher();
        return (host, main, repository);
    }

    private static void Close(Window window)
    {
        if (window.IsVisible)
        {
            window.Close();
        }
    }

    private static Button? FindButton(DependencyObject root, string content)
    {
        return FindButtons(root, content).FirstOrDefault();
    }

    private static List<Button> FindButtons(DependencyObject root, string content)
    {
        var buttons = new List<Button>();
        Visit(root, node =>
        {
            if (node is Button button && Equals(button.Content, content))
            {
                buttons.Add(button);
            }
        });
        return buttons;
    }

    private static List<ComboBox> FindComboBoxes(DependencyObject root)
    {
        var boxes = new List<ComboBox>();
        Visit(root, node =>
        {
            if (node is ComboBox box)
            {
                boxes.Add(box);
            }
        });
        return boxes;
    }

    private static List<TextBox> FindTextBoxes(DependencyObject root)
    {
        var boxes = new List<TextBox>();
        Visit(root, node =>
        {
            if (node is TextBox box)
            {
                boxes.Add(box);
            }
        });
        return boxes;
    }

    private static List<string> FindBlockTexts(DependencyObject root)
    {
        var texts = new List<string>();
        Visit(root, node =>
        {
            if (node is TextBlock block)
            {
                texts.Add(block.Text);
            }
        });
        return texts;
    }

    private static MenuItem RequireMenu(DependencyObject root, string header)
    {
        MenuItem? match = null;
        Visit(root, node =>
        {
            if (match is null && node is MenuItem item && Equals(item.Header, header))
            {
                match = item;
            }
        });
        Assert.NotNull(match);
        return match;
    }

    private static void Visit(DependencyObject root, Action<DependencyObject> visit)
    {
        var seen = new HashSet<DependencyObject>();
        Walk(root, seen, visit);
    }

    private static void Walk(DependencyObject root, HashSet<DependencyObject> seen, Action<DependencyObject> visit)
    {
        if (!seen.Add(root))
        {
            return;
        }

        visit(root);
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject node)
            {
                Walk(node, seen, visit);
            }
        }

        if (root is not Visual)
        {
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            Walk(VisualTreeHelper.GetChild(root, index), seen, visit);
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
