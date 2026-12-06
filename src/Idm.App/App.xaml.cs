using System.IO;
using System.Windows;
using Idm.App.Resources;
using Idm.App.Themes;
using Idm.Application.Settings;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;
using Idm.Infrastructure.SingleInstance;

namespace Idm.App;

/// <summary>
/// Starts as the single working instance, or hands off and exits.
/// The handshake is startup IPC only. This process does not download files on the UI thread.
/// </summary>
public partial class App : System.Windows.Application
{
    private InstanceStartup? _startup;

    /// <summary>Creates the application and selects Arabic as the UI language.</summary>
    public App()
    {
        UiText.UseArabic();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _ = StartAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeStartup();
        base.OnExit(e);
    }

    private async Task StartAsync()
    {
        try
        {
            _startup = new InstanceStartup();
            var decision = await _startup.DecideAsync();
            if (!Dispatcher.CheckAccess())
            {
                await Dispatcher.InvokeAsync(() => ApplyDecision(decision));
                return;
            }

            ApplyDecision(decision);
        }
        catch (Exception exception)
        {
            Environment.ExitCode = 2;
            MessageBox.Show(
                UiText.ForException(exception),
                UiText.Get("App.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(2);
        }
    }

    private void ApplyDecision(InstanceDecision decision)
    {
        if (decision.ExitCode is int exitCode)
        {
            if (!string.IsNullOrWhiteSpace(decision.Message))
            {
                MessageBox.Show(
                    decision.Message,
                    UiText.Get("App.Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Environment.ExitCode = exitCode;
            Shutdown(exitCode);
            return;
        }

        var settings = LoadSettings();
        ThemeService.Apply(Current.Resources, settings.Theme);
        var window = new MainWindow();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
        window.ApplyCaptureSettings(settings);
    }

    private static AppSettings LoadSettings()
    {
        using var database = new IdmDb(SettingsDatabasePath());
        ISettingsStore store = new SqliteSettingsStore(database);
        return store.Load();
    }

    private static string SettingsDatabasePath()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(folder, "IDM", "idm.sqlite");
    }

    private void DisposeStartup()
    {
        var startup = Interlocked.Exchange(ref _startup, null);
        if (startup is null)
        {
            return;
        }

        startup.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
