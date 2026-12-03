using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.Resources;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public sealed class AddUrlWindowTests
{
    [Fact]
    public void AddUrlButtonShowsTheErrorResourceAndDoesNotCreateARow()
    {
        RunOnSta(() =>
        {
            var repository = new MemoryRepository();
            var addUrl = new AddUrlViewModel(new AddDownloadHandler(repository), silentMode: false);
            var window = new AddUrlWindow(addUrl);
            try
            {
                window.Show();
                PumpDispatcher();
                addUrl.Address = "javascript:alert(1)";
                var button = FindButton(window, UiText.Get("AddUrl.Add"));
                Assert.NotNull(button);
                Assert.Equal("إضافة عنوان", window.Title);
                var command = button.Command;
                Assert.NotNull(command);
                command.Execute(null);
                PumpDispatcher();

                var expected = string.Join(
                    Environment.NewLine,
                    UiText.Get(AddDownloadErrors.SchemeNotAllowed),
                    UiText.Get(AddDownloadErrors.EmptyHost));
                Assert.Equal(expected, addUrl.ErrorText);
                Assert.Equal("بروتوكول العنوان غير مقبول للتحميل.", UiText.Get(AddDownloadErrors.SchemeNotAllowed));
                Assert.DoesNotContain("Scheme '", addUrl.ErrorText, StringComparison.Ordinal);
                Assert.DoesNotContain("javascript", addUrl.ErrorText, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(expected, string.Join("\n", FindBlockTexts(window)), StringComparison.Ordinal);
                Assert.False(addUrl.Accepted);
                Assert.False(addUrl.ShowFileInfo);
                Assert.True(window.IsVisible);
                Assert.Empty(repository.List());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ValidHttpsAddressCreatesOneJobInSilentMode()
    {
        RunOnSta(() =>
        {
            var repository = new MemoryRepository();
            var root = Path.Combine(Path.GetTempPath(), "idm-add-url-" + Guid.NewGuid().ToString("N"));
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
            var addUrl = main.CreateAddUrl();
            var window = new AddUrlWindow(addUrl);
            try
            {
                window.Show();
                PumpDispatcher();
                addUrl.Address = "https://example.com/a.bin";
                var button = FindButton(window, "إضافة عنوان");
                Assert.NotNull(button);
                var command = button.Command;
                Assert.NotNull(command);
                command.Execute(null);
                PumpDispatcher();

                Assert.True(addUrl.Accepted);
                Assert.False(addUrl.ShowFileInfo);
                Assert.Equal("", addUrl.ErrorText);
                Assert.False(window.IsVisible);
                Assert.Empty(repository.List());

                main.CompleteSilentAdd(addUrl.AcceptedAddress);

                var job = Assert.Single(repository.List());
                Assert.Equal("https://example.com/a.bin", job.Url);
                Assert.Equal(DownloadProtocol.Https, job.Protocol);
                Assert.Equal(general.Id, job.CategoryId);
                Assert.Equal(job.Id, Assert.Single(main.Jobs).Id);
            }
            finally
            {
                if (window.IsVisible)
                {
                    window.Close();
                }
            }
        });
    }

    [Fact]
    public void ValidHttpsAddressOpensTheFileInfoDialogAndCreatesOneJob()
    {
        RunOnSta(() =>
        {
            var repository = new MemoryRepository();
            var root = Path.Combine(Path.GetTempPath(), "idm-add-url-" + Guid.NewGuid().ToString("N"));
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
                silentMode: false);
            var addUrl = main.CreateAddUrl();

            addUrl.Address = "https://example.com/a.bin";
            addUrl.AddCommand.Execute(null);

            Assert.True(addUrl.Accepted);
            Assert.True(addUrl.ShowFileInfo);
            Assert.Equal("", addUrl.ErrorText);
            Assert.Empty(repository.List());

            main.AddAddress = addUrl.AcceptedAddress;
            var info = main.CreateDownloadInfo(main.AddAddress, startWhileDialogIsOpen: false);
            info.Open();

            var job = Assert.Single(repository.List());
            Assert.Equal("https://example.com/a.bin", job.Url);
            Assert.Equal(DownloadProtocol.Https, job.Protocol);
            Assert.Same(job, info.Job);
        });
    }

    [Fact]
    public void TheInterfaceDoesNotConstructADownloadJobOrTouchSqlite()
    {
        var root = FindProjectRoot("Idm.App");
        foreach (var relative in new[]
                 {
                     Path.Combine("Views", "AddUrlWindow.xaml"),
                     Path.Combine("Views", "AddUrlWindow.xaml.cs"),
                     Path.Combine("ViewModels", "AddUrlViewModel.cs"),
                     Path.Combine("ViewModels", "DownloadInfoViewModel.cs"),
                 })
        {
            var source = File.ReadAllText(Path.Combine(root, relative));
            Assert.DoesNotContain("new DownloadJob", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.Data.Sqlite", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SqliteConnection", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SqliteDownloadRepository", source, StringComparison.Ordinal);
        }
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
