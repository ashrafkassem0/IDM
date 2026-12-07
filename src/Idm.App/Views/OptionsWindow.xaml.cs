using System.Windows;
using Idm.App.Browser;
using Idm.App.Resources;
using Idm.App.Themes;
using Idm.Domain.Settings;

namespace Idm.App.Views;

/// <summary>
/// Theme and browser-capture options.
/// A theme change is saved and applied to the open windows.
/// </summary>
public partial class OptionsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _save;
    private readonly Func<BrowserInstallResult> _install;

    /// <summary>Creates the dialog around the current settings.</summary>
    public OptionsWindow(AppSettings settings, Action<AppSettings> save, Func<BrowserInstallResult> install)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(install);
        InitializeComponent();
        _settings = settings;
        _save = save;
        _install = install;
        BrowserStatus.Text = UiText.Get("Options.BrowserHint");
    }

    private void OnLight(object sender, RoutedEventArgs e)
    {
        ApplyTheme(AppTheme.Light);
    }

    private void OnDark(object sender, RoutedEventArgs e)
    {
        ApplyTheme(AppTheme.Dark);
    }

    private void OnInstall(object sender, RoutedEventArgs e)
    {
        var result = _install();
        BrowserStatus.Text = Describe(result);
        if (result.Status == BrowserInstallStatus.Ready)
        {
            MessageBox.Show(Describe(result), UiText.Get("Options.Title"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ApplyTheme(AppTheme theme)
    {
        var updated = new AppSettings(
            _settings.CaptureExtensions,
            _settings.SiteExceptions,
            _settings.ConnectionExceptions,
            _settings.Quota,
            theme,
            _settings.SilentMode,
            _settings.ConnectionTimeout,
            _settings.GlobalConnectionLimit,
            _settings.CompletionSoundPath,
            _settings.FailureSoundPath,
            _settings.ForceCaptureKey,
            _settings.PreventCaptureKey,
            _settings.UserTemplates,
            _settings.ProxyBypass,
            _settings.ProxyScript,
            _settings.SystemProxy,
            _settings.SchemeProxies,
            _settings.AntivirusExecutablePath,
            _settings.AntivirusArgumentTemplate);
        _save(updated);
        if (System.Windows.Application.Current is not null)
        {
            ThemeService.Apply(System.Windows.Application.Current.Resources, theme);
        }
    }

    /// <summary>Arabic text for an install attempt.</summary>
    public static string Describe(BrowserInstallResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.UserMessage))
        {
            return result.UserMessage;
        }

        return result.Status switch
        {
            BrowserInstallStatus.Ready => UiText.Get("Options.Installed"),
            BrowserInstallStatus.MissingExtension => UiText.Get("Options.MissingExtension"),
            BrowserInstallStatus.MissingHost => UiText.Get("Options.MissingHost"),
            _ => UiText.Get("Options.InstallFailed"),
        };
    }
}
