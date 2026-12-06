using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Idm.App.Controls;
using Idm.App.Themes;
using Idm.Application.Settings;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.App.Tests;

public sealed class ThemeTests : IDisposable
{
    private readonly string _directory;

    public ThemeTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-theme-" + Guid.NewGuid().ToString("N"));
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
    public void SwitchingThemeWhileAJobIsRunningDoesNotStopOrCancel()
    {
        RunOnSta(SwitchThemeWhileRunning);
    }

    [Fact]
    public void SavedDarkThemeIsAppliedByTheNextStartupLoad()
    {
        RunOnSta(LoadSavedDarkTheme);
    }

    [Fact]
    public void StartupWithoutASavedThemeAppliesLight()
    {
        RunOnSta(LoadDefaultLightTheme);
    }

    [Fact]
    public void DarkTextOnPrimarySurfaceMeetsContrast()
    {
        RunOnSta(AssertDarkContrast);
    }

    [Fact]
    public void LightTextOnPrimarySurfaceMeetsContrast()
    {
        RunOnSta(AssertLightContrast);
    }

    private static void SwitchThemeWhileRunning()
    {
        var worker = new RunningJob();
        var host = new Border();
        var bar = new SegmentBar();
        host.Child = bar;

        ThemeService.Apply(host.Resources, AppTheme.Dark, worker);
        var darkRemaining = BrushColor(bar.RemainingBrush);
        AssertPinkAndBlue(bar);
        Assert.EndsWith("Dark.xaml", ThemeSource(host.Resources), StringComparison.OrdinalIgnoreCase);

        ThemeService.Apply(host.Resources, AppTheme.Light, worker);
        var lightRemaining = BrushColor(bar.RemainingBrush);
        AssertPinkAndBlue(bar);
        Assert.NotEqual(darkRemaining, lightRemaining);
        Assert.EndsWith("Light.xaml", ThemeSource(host.Resources), StringComparison.OrdinalIgnoreCase);
        Assert.Single(host.Resources.MergedDictionaries);

        Assert.True(worker.IsRunning);
        Assert.Equal(0, worker.StopCalls);
        Assert.Equal(0, worker.CancelCalls);
        Assert.Equal(0, worker.DisposeCalls);
    }

    private void LoadSavedDarkTheme()
    {
        var path = Path.Combine(_directory, "dark.sqlite");
        var settings = new AppSettings([], [], [], quota: null, AppTheme.Dark, silentMode: false);
        using (var database = new IdmDb(path))
        {
            new SqliteSettingsStore(database).Save(settings);
        }

        using var reopened = new IdmDb(path);
        ISettingsStore store = new SqliteSettingsStore(reopened);
        var resources = new ResourceDictionary();
        ThemeService.Apply(resources, AppTheme.Light);
        var theme = ThemeService.ApplyAtStartup(resources, store);

        Assert.Equal(AppTheme.Dark, theme);
        Assert.EndsWith("Dark.xaml", ThemeSource(resources), StringComparison.OrdinalIgnoreCase);
        Assert.Single(resources.MergedDictionaries);
        Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Text]);
        Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Surface]);
    }

    private void LoadDefaultLightTheme()
    {
        var path = Path.Combine(_directory, "light.sqlite");
        using var database = new IdmDb(path);
        ISettingsStore store = new SqliteSettingsStore(database);
        var resources = new ResourceDictionary();
        var theme = ThemeService.ApplyAtStartup(resources, store);

        Assert.Equal(AppTheme.Light, theme);
        Assert.EndsWith("Light.xaml", ThemeSource(resources), StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertDarkContrast()
    {
        var resources = new ResourceDictionary();
        ThemeService.Apply(resources, AppTheme.Dark);
        var text = Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Text]).Color;
        var surface = Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Surface]).Color;
        var textLuminance = RelativeLuminance(text);
        var surfaceLuminance = RelativeLuminance(surface);
        var contrast = ContrastRatio(textLuminance, surfaceLuminance);

        Assert.True(textLuminance > surfaceLuminance);
        Assert.True(
            contrast >= 4.5,
            string.Create(CultureInfo.InvariantCulture, $"Contrast was {contrast:0.00}."));
    }

    private static void AssertLightContrast()
    {
        var resources = new ResourceDictionary();
        ThemeService.Apply(resources, AppTheme.Light);
        var text = Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Text]).Color;
        var surface = Assert.IsType<SolidColorBrush>(resources[ThemeKeys.Surface]).Color;
        var contrast = ContrastRatio(RelativeLuminance(text), RelativeLuminance(surface));
        Assert.True(
            contrast >= 4.5,
            string.Create(CultureInfo.InvariantCulture, $"Contrast was {contrast:0.00}."));
    }

    private static void AssertPinkAndBlue(SegmentBar bar)
    {
        var start = BrushColor(bar.StartBrush);
        var received = BrushColor(bar.ReceivedBrush);
        Assert.True(start.R > start.G && start.B > start.G);
        Assert.True(received.B > received.R && received.B > received.G);
    }

    private static Color BrushColor(Brush? brush)
    {
        return Assert.IsType<SolidColorBrush>(brush).Color;
    }

    private static string ThemeSource(ResourceDictionary resources)
    {
        var applied = Assert.Single(resources.MergedDictionaries);
        var source = applied.Source;
        Assert.NotNull(source);
        return source.IsAbsoluteUri ? source.AbsoluteUri : source.OriginalString;
    }

    private static double ContrastRatio(double first, double second)
    {
        var lighter = Math.Max(first, second);
        var darker = Math.Min(first, second);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    private static double Channel(byte component)
    {
        var value = component / 255d;
        if (value <= 0.04045)
        {
            return value / 12.92;
        }

        return Math.Pow((value + 0.055) / 1.055, 2.4);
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

    private sealed class RunningJob : IRunningTransfer
    {
        public bool IsRunning { get; private set; } = true;

        public int StopCalls { get; private set; }

        public int CancelCalls { get; private set; }

        public int DisposeCalls { get; private set; }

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
}
