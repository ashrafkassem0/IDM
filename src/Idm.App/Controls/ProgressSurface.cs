using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using Idm.App.Resources;
using Idm.App.Themes;

namespace Idm.App.Controls;

/// <summary>Where the progress surface is drawn. This value does not stop a transfer.</summary>
public enum ProgressSurfacePlacement
{
    /// <summary>Shown above other windows.</summary>
    Front,

    /// <summary>Shown minimized.</summary>
    Minimized,

    /// <summary>Not shown. The transfer keeps running.</summary>
    Hidden,
}

/// <summary>
/// Placement chosen for <see cref="ProgressSurface"/>.
/// Hidden, minimized, and front are interface flags.
/// </summary>
public sealed class ProgressSurfaceSetting
{
    /// <summary>
    /// Stores <paramref name="placement"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="placement"/> is not a defined value.</exception>
    public ProgressSurfaceSetting(ProgressSurfacePlacement placement)
    {
        if (!Enum.IsDefined(placement))
        {
            throw new ArgumentOutOfRangeException(nameof(placement), placement, "Placement is not defined.");
        }

        Placement = placement;
    }

    /// <summary>Front, minimized, or hidden.</summary>
    public ProgressSurfacePlacement Placement { get; }
}

/// <summary>
/// Stop and cancel hooks for a transfer the progress surface is showing.
/// <see cref="ProgressSurface.Apply"/> does not call either method.
/// </summary>
public interface IProgressSurfaceTransfer
{
    /// <summary>Stops the transfer. The progress surface does not call this.</summary>
    void Stop();

    /// <summary>Cancels the transfer. The progress surface does not call this.</summary>
    void Cancel();
}

/// <summary>
/// Speed and remaining time for one download, plus a placement flag.
/// Applying a placement does not stop or cancel the worker or the coordinator.
/// This type does not open a file and does not read the network.
/// </summary>
public sealed class ProgressSurface
{
    /// <summary>Creates a surface in front, with no speed yet.</summary>
    public ProgressSurface()
    {
        Placement = ProgressSurfacePlacement.Front;
    }

    /// <summary>Last placement applied. Defaults to <see cref="ProgressSurfacePlacement.Front"/>.</summary>
    public ProgressSurfacePlacement Placement { get; private set; }

    /// <summary>True when <see cref="Placement"/> is <see cref="ProgressSurfacePlacement.Hidden"/>.</summary>
    public bool IsHidden => Placement == ProgressSurfacePlacement.Hidden;

    /// <summary>Bytes per second last reported. Zero until <see cref="SetProgress"/>.</summary>
    public double SpeedBytesPerSecond { get; private set; }

    /// <summary>Time left last reported. Null until a finite remaining time is set.</summary>
    public TimeSpan? Remaining { get; private set; }

    /// <summary>Speed text, such as <c>2.0 KB/s</c>.</summary>
    public string SpeedText => FormatSpeed(SpeedBytesPerSecond);

    /// <summary>Remaining text, such as <c>02:00</c>, or the localized unknown label when no time has been set.</summary>
    public string RemainingText => FormatRemaining(Remaining);

    /// <summary>
    /// Stores the speed and the remaining time. This does not read a file or a socket.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bytesPerSecond"/> is negative or not finite, or <paramref name="remaining"/> is negative.
    /// </exception>
    public void SetProgress(double bytesPerSecond, TimeSpan? remaining)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bytesPerSecond),
                bytesPerSecond,
                "Speed must be a finite value that is zero or greater.");
        }

        if (remaining is { Ticks: < 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(remaining), remaining, "Remaining cannot be negative.");
        }

        SpeedBytesPerSecond = bytesPerSecond;
        Remaining = remaining;
    }

    /// <summary>
    /// Stores <paramref name="setting"/>. Hidden, minimized, and front change only this surface.
    /// <paramref name="worker"/> and <paramref name="coordinator"/> are not stopped or cancelled.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="setting"/>, <paramref name="worker"/>, or <paramref name="coordinator"/> is null.
    /// </exception>
    public void Apply(
        ProgressSurfaceSetting setting,
        IProgressSurfaceTransfer worker,
        IProgressSurfaceTransfer coordinator)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(coordinator);
        Placement = setting.Placement;
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        const double kilobyte = 1024d;
        const double megabyte = kilobyte * kilobyte;
        if (bytesPerSecond < kilobyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond:0} B/s");
        }

        if (bytesPerSecond < megabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / kilobyte:0.0} KB/s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / megabyte:0.00} MB/s");
    }

    private static string FormatRemaining(TimeSpan? remaining)
    {
        if (remaining is null)
        {
            return UiText.Get("Progress.Unknown");
        }

        var value = remaining.Value;
        var hours = (long)value.TotalHours;
        if (hours >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{hours}:{value.Minutes:00}:{value.Seconds:00}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value.Minutes:00}:{value.Seconds:00}");
    }
}

/// <summary>
/// Small window for <see cref="ProgressSurface"/>.
/// Hiding, minimizing, or bringing it forward does not stop or cancel the transfer.
/// </summary>
public sealed class ProgressSurfaceWindow : Window
{
    private readonly ProgressSurface _surface;
    private readonly TextBlock _speedText;
    private readonly TextBlock _remainingText;

    /// <summary>Creates a tool window bound to <paramref name="surface"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="surface"/> is null.</exception>
    public ProgressSurfaceWindow(ProgressSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
        FlowDirection = FlowDirection.RightToLeft;
        Language = XmlLanguage.GetLanguage("ar");
        Title = UiText.Get("Progress.Title");
        Width = 280;
        Height = 96;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;

        _speedText = new TextBlock { Margin = new Thickness(12, 12, 12, 0) };
        _remainingText = new TextBlock { Margin = new Thickness(12, 4, 12, 12) };
        Content = new StackPanel
        {
            Children = { _speedText, _remainingText },
        };
        SetResourceReference(BackgroundProperty, ThemeKeys.Surface);
        SetResourceReference(ForegroundProperty, ThemeKeys.Text);
        Refresh();
    }

    /// <summary>Surface this window draws.</summary>
    public ProgressSurface Surface => _surface;

    /// <summary>
    /// Copies the speed and remaining time, then updates the text on the UI thread.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bytesPerSecond"/> is negative or not finite, or <paramref name="remaining"/> is negative.
    /// </exception>
    public void SetProgress(double bytesPerSecond, TimeSpan? remaining)
    {
        var speed = bytesPerSecond;
        var left = remaining;
        if (!Dispatcher.CheckAccess())
        {
            _surface.SetProgress(speed, left);
            _ = Dispatcher.InvokeAsync(() => Refresh(), DispatcherPriority.Normal);
            return;
        }

        _surface.SetProgress(speed, left);
        Refresh();
    }

    /// <summary>
    /// Applies <paramref name="setting"/> to the window.
    /// <paramref name="worker"/> and <paramref name="coordinator"/> are not stopped or cancelled.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="setting"/>, <paramref name="worker"/>, or <paramref name="coordinator"/> is null.
    /// </exception>
    public void ApplySetting(
        ProgressSurfaceSetting setting,
        IProgressSurfaceTransfer worker,
        IProgressSurfaceTransfer coordinator)
    {
        _surface.Apply(setting, worker, coordinator);
        switch (setting.Placement)
        {
            case ProgressSurfacePlacement.Front:
                ShowInFront();
                break;
            case ProgressSurfacePlacement.Minimized:
                ShowMinimized();
                break;
            case ProgressSurfacePlacement.Hidden:
                Hide();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(setting), setting.Placement, "Placement is not defined.");
        }
    }

    private void ShowInFront()
    {
        Topmost = true;
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void ShowMinimized()
    {
        Topmost = false;
        if (!IsVisible)
        {
            Show();
        }

        WindowState = WindowState.Minimized;
    }

    private void Refresh()
    {
        _speedText.Text = _surface.SpeedText;
        _remainingText.Text = _surface.RemainingText;
    }
}
