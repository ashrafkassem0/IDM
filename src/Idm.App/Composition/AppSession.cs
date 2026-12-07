using System.Globalization;
using System.IO;
using Idm.App.Resources;
using System.Windows.Threading;
using Idm.App.Browser;
using Idm.App.Transfers;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Application.Ipc;
using Idm.Application.Settings;
using Idm.Domain.Intake;
using Idm.Domain.Settings;
using Idm.Infrastructure.Ipc;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace Idm.App.Composition;

/// <summary>
/// Opens the database, the main view, the transfer, and the browser host.
/// The window is created by the caller on the same thread.
/// </summary>
public sealed class AppSession : IAsyncDisposable
{
    private readonly IdmDb _database;
    private readonly DownloadTransport _transport;
    private readonly Dispatcher _dispatcher;
    private PipeServer? _pipe;
    private Task? _pipeRun;

    private AppSession(
        IdmDb database,
        MainViewModel viewModel,
        AppSettings settings,
        ISettingsStore settingsStore,
        DownloadTransport transport,
        BrowserIntegration browser,
        Dispatcher dispatcher)
    {
        _database = database;
        ViewModel = viewModel;
        Settings = settings;
        SettingsStore = settingsStore;
        _transport = transport;
        Browser = browser;
        _dispatcher = dispatcher;
    }

    /// <summary>Jobs, categories, and commands for the main window.</summary>
    public MainViewModel ViewModel { get; }

    /// <summary>Settings loaded at startup. Theme changes replace this value.</summary>
    public AppSettings Settings { get; private set; }

    /// <summary>Store that keeps a theme change.</summary>
    public ISettingsStore SettingsStore { get; }

    /// <summary>Chrome and Edge capture installer.</summary>
    public BrowserIntegration Browser { get; }

    /// <summary>
    /// Opens <paramref name="databasePath"/> and loads the window model.
    /// Call this on the window thread so progress returns to that dispatcher.
    /// </summary>
    public static AppSession Open(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var database = new IdmDb(databasePath);
        try
        {
            new CategorySeeder(database).Seed();
            var catalog = new SqliteCatalog(database);
            catalog.SeedQueueIfEmpty();
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            ISettingsStore settingsStore = new SqliteSettingsStore(database);
            var settings = settingsStore.Load();
            var viewModel = new MainViewModel(
                repository,
                catalog.ListCategories(),
                catalog.ListQueues(),
                silentMode: settings.SilentMode,
                grabberProjects: TryGrabber(database),
                settings: settings);
            var transport = new DownloadTransport(repository, viewModel);
            viewModel.ResumeInterrupted();
            return new AppSession(
                database,
                viewModel,
                settings,
                settingsStore,
                transport,
                new BrowserIntegration(),
                Dispatcher.CurrentDispatcher);
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>Listens for browser and command-line add requests.</summary>
    public void StartPipe()
    {
        if (_pipe is not null)
        {
            return;
        }

        var pipe = new PipeServer(onCommand: Execute);
        _pipe = pipe;
        _pipeRun = pipe.RunAsync();
    }

    /// <summary>
    /// Packs the capture extension and registers it for Chrome and Edge.
    /// A missing extension or host is reported and does not throw.
    /// </summary>
    public BrowserInstallResult InstallBrowser(bool openChrome)
    {
        var extension = BrowserIntegration.FindExtensionDirectory();
        var host = BrowserIntegration.FindHostExecutable();
        var data = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IDM",
            "browser");
        var result = Browser.Install(extension ?? "", host ?? "", data);
        if (result.Status != BrowserInstallStatus.Ready)
        {
            return result;
        }

        var staged = Path.Combine(data, "extension");
        if (!File.Exists(Path.Combine(staged, "manifest.json")))
        {
            return result;
        }

        var unpacked = Path.Combine(data, "unpacked");
        ChromeUnpackedInstaller.WriteUnpacked(staged, unpacked);
        if (ChromeUnpackedInstaller.IsInstalled(result.ExtensionId))
        {
            return result;
        }

        var marker = Path.Combine(data, "chrome-prompted.txt");
        if (openChrome || !File.Exists(marker))
        {
            ChromeUnpackedInstaller.ShowInstallSteps(unpacked);
            File.WriteAllText(marker, "1");
        }

        return result with
        {
            UserMessage = string.Format(CultureInfo.CurrentCulture, UiText.Get("Options.ChromeManual"), unpacked),
        };
    }

    /// <summary>Saves <paramref name="settings"/> and keeps them for the next options visit.</summary>
    public void Remember(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SettingsStore.Save(settings);
        Settings = settings;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _transport.Dispose();
        Browser.Dispose();
        if (_pipe is not null)
        {
            await _pipe.DisposeAsync().ConfigureAwait(false);
        }

        if (_pipeRun is not null)
        {
            try
            {
                await _pipeRun.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _database.Dispose();
    }

    private string? Execute(HostCommand command)
    {
        try
        {
            return _dispatcher.Invoke(() => Apply(command));
        }
        catch (Exception exception)
        {
            return exception.GetType().Name;
        }
    }

    private string? Apply(HostCommand command)
    {
        switch (command)
        {
            case Ping:
                return null;
            case AddDownload add:
                return ViewModel.AcceptBrowserDownload(new DownloadIntent(add.Url, IntentSource.BrowserClick));
            case StartQueue start:
                Guid? queueId = null;
                var found = false;
                foreach (var queue in ViewModel.Queues)
                {
                    if (string.Equals(queue.Name, start.QueueName, StringComparison.OrdinalIgnoreCase))
                    {
                        queueId = queue.Id;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    return "Queue was not found.";
                }

                ViewModel.StartWaiting(queueId);
                return null;
            default:
                return "Command is not supported.";
        }
    }

    private static IGrabberProjectRepository? TryGrabber(IdmDb database)
    {
        try
        {
            return new SqliteGrabberProjectRepository(database);
        }
        catch (SqliteException)
        {
            return null;
        }
    }
}
