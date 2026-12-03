using System.Windows;
using Idm.Infrastructure.SingleInstance;

namespace Idm.App;

/// <summary>
/// Starts as the single working instance, or hands off and exits.
/// The handshake is startup IPC only. This process does not download files on the UI thread.
/// </summary>
public partial class App : System.Windows.Application
{
    private InstanceStartup? _startup;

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
            MessageBox.Show(exception.Message, "IDM", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
        }
    }

    private void ApplyDecision(InstanceDecision decision)
    {
        if (decision.ExitCode is int exitCode)
        {
            if (!string.IsNullOrWhiteSpace(decision.Message))
            {
                MessageBox.Show(decision.Message, "IDM", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Environment.ExitCode = exitCode;
            Shutdown(exitCode);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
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
