using System.IO;
using System.Windows;
using Idm.App.Browser;
using Idm.App.Composition;
using Idm.App.Resources;
using Idm.App.Themes;
using Idm.App.Views;
using Idm.Infrastructure.SingleInstance;

namespace Idm.App;

/// <summary>
/// Starts as the single working instance, or hands off and exits.
/// The handshake is startup IPC only. This process does not download files on the UI thread.
/// </summary>
public partial class App : System.Windows.Application
{
    private InstanceStartup? _startup;
    private AppSession? _session;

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

        var session = AppSession.Open(DatabasePath());
        _session = session;
        ThemeService.Apply(Current.Resources, session.Settings.Theme);
        var window = new MainWindow(session.ViewModel);
        window.UseSession(session);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
        window.ApplyCaptureSettings(session.Settings);
        session.StartPipe();
        _ = InstallBrowserAsync(session, window);
    }

    private static async Task InstallBrowserAsync(AppSession session, MainWindow window)
    {
        var result = await Task.Run(() => session.InstallBrowser(openChrome: false)).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(result.UserMessage) && (result.Status != BrowserInstallStatus.Ready || !result.Fresh))
        {
            return;
        }

        await window.Dispatcher.InvokeAsync(() =>
            MessageBox.Show(
                OptionsWindow.Describe(result),
                UiText.Get("App.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Information));
    }

    private static string DatabasePath()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(folder, "IDM", "idm.sqlite");
    }

    private void DisposeStartup()
    {
        var startup = Interlocked.Exchange(ref _startup, null);
        if (startup is not null)
        {
            startup.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        var session = Interlocked.Exchange(ref _session, null);
        if (session is not null)
        {
            session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
