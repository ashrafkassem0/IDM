using System.Windows;
using Idm.Application.Settings;
using Idm.Domain.Settings;

namespace Idm.App.Themes;

/// <summary>
/// A transfer that is already running.
/// <see cref="ThemeService"/> does not stop, cancel, or dispose it, and it does not construct a download worker.
/// </summary>
public interface IRunningTransfer
{
    /// <summary>Stops the transfer. A theme change does not call this.</summary>
    void Stop();

    /// <summary>Cancels the transfer. A theme change does not call this.</summary>
    void Cancel();

    /// <summary>Releases the transfer. A theme change does not call this.</summary>
    void Dispose();
}

/// <summary>
/// Swaps the light and dark dictionaries.
/// The default theme is <see cref="AppTheme.Light"/>.
/// Startup passes <c>Application.Current.Resources</c> so the windows and the segment bar follow the saved choice.
/// Changing the theme does not construct a download worker and does not stop a running transfer.
/// </summary>
public static class ThemeService
{
    /// <summary>
    /// Replaces any theme dictionary in <paramref name="resources"/> with <paramref name="theme"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="resources"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="theme"/> is not a defined value.</exception>
    public static void Apply(ResourceDictionary resources, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var dictionary = Load(theme);
        RemoveThemeDictionaries(resources);
        resources.MergedDictionaries.Add(dictionary);
    }

    /// <summary>
    /// Applies <paramref name="theme"/> while <paramref name="worker"/> keeps running.
    /// This method does not call <see cref="IRunningTransfer.Stop"/>, <see cref="IRunningTransfer.Cancel"/>,
    /// or <see cref="IRunningTransfer.Dispose"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="resources"/> or <paramref name="worker"/> is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="theme"/> is not a defined value.</exception>
    public static void Apply(ResourceDictionary resources, AppTheme theme, IRunningTransfer worker)
    {
        ArgumentNullException.ThrowIfNull(worker);
        Apply(resources, theme);
    }

    /// <summary>
    /// Startup path. Loads the theme from <paramref name="store"/> and applies it to <paramref name="resources"/>.
    /// A missing or unreadable theme stays <see cref="AppTheme.Light"/>.
    /// This method does not construct a download worker.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="resources"/> or <paramref name="store"/> is null.
    /// </exception>
    public static AppTheme ApplyAtStartup(ResourceDictionary resources, ISettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var theme = store.Load().Theme;
        Apply(resources, theme);
        return theme;
    }

    private static ResourceDictionary Load(AppTheme theme)
    {
        if (!Enum.IsDefined(theme))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), theme, "Theme is not defined.");
        }

        var file = theme == AppTheme.Dark ? "Dark.xaml" : "Light.xaml";
        return new ResourceDictionary
        {
            Source = new Uri($"/Idm.App;component/Themes/{file}", UriKind.Relative),
        };
    }

    private static void RemoveThemeDictionaries(ResourceDictionary resources)
    {
        var merged = resources.MergedDictionaries;
        for (var index = merged.Count - 1; index >= 0; index--)
        {
            if (IsThemeDictionary(merged[index]))
            {
                merged.RemoveAt(index);
            }
        }
    }

    private static bool IsThemeDictionary(ResourceDictionary dictionary)
    {
        var source = dictionary.Source;
        if (source is null)
        {
            return false;
        }

        var text = source.IsAbsoluteUri ? source.AbsoluteUri : source.OriginalString;
        return text.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase);
    }
}
