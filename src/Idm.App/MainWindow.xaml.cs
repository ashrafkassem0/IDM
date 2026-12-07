using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Idm.App.Browser;
using Idm.App.Composition;
using Idm.App.Intake;
using Idm.App.Resources;
using Idm.App.Shell;
using Idm.App.Themes;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Intake;
using Idm.Domain.Intake;
using Idm.Domain.Settings;
using Idm.Infrastructure.Ipc;
using Microsoft.Win32;

namespace Idm.App;

/// <summary>
/// Main window. Its data context is a <see cref="MainViewModel"/>.
/// Dropped text uses the same intake as Add URL. The drop target hides instead of closing.
/// Clipboard text with a watched extension uses that same add path, with a clipboard source.
/// A text file is read as UTF-8. Its addresses are reviewed before any task is created.
/// </summary>
public partial class MainWindow : Window
{
    private readonly DispatcherTimer _speedTimer;
    private readonly SessionSpeed _speed = new();
    private MainViewModel? _viewModel;
    private DropTargetWindow? _dropTarget;
    private ClipboardWatcher? _clipboard;
    private IRunningTransfer? _engine;
    private PipeServer? _pipe;
    private HttpZipRangeReader? _archiveReader;
    private DateTime _speedClock;
    private AppSession? _session;

    /// <summary>Creates the window with an empty data context.</summary>
    public MainWindow()
    {
        InitializeComponent();
        JobsGrid.JobOpened += OnJobOpened;
        _speedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _speedTimer.Tick += OnSpeedSample;
        DataContextChanged += OnDataContextChanged;
        StateChanged += OnWindowStateChanged;
        Loaded += OnLoaded;
    }

    /// <summary>Creates the window and binds it to <paramref name="viewModel"/>.</summary>
    public MainWindow(MainViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
    }

    /// <summary>Connects options, the scheduler, and browser installation to <paramref name="session"/>.</summary>
    public void UseSession(AppSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = null;
            _viewModel.ShowDroppedFileInfo = null;
            _viewModel.BrowserDownloadStarted = null;
        }

        _viewModel = e.NewValue as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = () => ShowFileInfo(IntentSource.Manual);
            _viewModel.ShowDroppedFileInfo = OnDroppedFileInfo;
            _viewModel.BrowserDownloadStarted = BringForward;
        }

        _speed.Reset();
        _speedClock = DateTime.UtcNow;
        ShowSpeed();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _speedClock = DateTime.UtcNow;
        ApplyWindowState();
        _speedTimer.Start();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        ApplyWindowState();
    }

    private void ApplyWindowState()
    {
        var maximized = WindowState == WindowState.Maximized;
        ShellRoot.Margin = maximized ? new Thickness(7) : new Thickness(0);
        WindowMaxIcon.Text = maximized ? "\uE923" : "\uE922";
        WindowMaxButton.ToolTip = UiText.Get(maximized ? "Shell.Restore" : "Shell.Maximize");
        UpdateCaptionHeight();
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        var radius = HeaderShell.CornerRadius.TopLeft;
        HeaderShell.Clip = new RectangleGeometry(
            new Rect(0, 0, e.NewSize.Width, e.NewSize.Height),
            radius,
            radius);
    }

    private void OnTitleBandSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCaptionHeight();
    }

    private void UpdateCaptionHeight()
    {
        if (!IsLoaded || TitleBand.ActualHeight <= 0)
        {
            return;
        }

        var origin = TitleBand.TranslatePoint(new Point(0, 0), this);
        var caption = origin.Y + TitleBand.ActualHeight;
        if (!double.IsFinite(caption) || caption <= 0)
        {
            return;
        }

        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome is null)
        {
            return;
        }

        chrome.CaptionHeight = caption;
    }

    private void OnMinimizeWindow(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeWindow(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseWindow(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnSpeedSample(object? sender, EventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var elapsed = _speedClock == default ? 0 : (now - _speedClock).TotalSeconds;
        _speedClock = now;
        var jobs = _viewModel?.Jobs;
        if (jobs is null)
        {
            _speed.Observe([], elapsed);
        }
        else
        {
            var observations = new SpeedObservation[jobs.Count];
            for (var index = 0; index < jobs.Count; index++)
            {
                var job = jobs[index];
                observations[index] = new SpeedObservation(job.Id, job.ReceivedBytes);
            }

            _speed.Observe(observations, elapsed);
            _viewModel?.ApplyJobSpeeds(_speed.JobBytesPerSecond);
        }

        ShowSpeed();
    }

    private void ShowSpeed()
    {
        SpeedValue.Text = _speed.HasSpeed
            ? SessionSpeed.Format(_speed.BytesPerSecond)
            : UiText.Get("Shell.SpeedUnknown");
        DrawSpeed(_speed.Samples);
    }

    private void DrawSpeed(IReadOnlyList<double> samples)
    {
        var width = SpeedPlot.ActualWidth > 0 ? SpeedPlot.ActualWidth : SpeedPlot.Width;
        var height = SpeedPlot.ActualHeight > 0 ? SpeedPlot.ActualHeight : SpeedPlot.Height;
        if (samples.Count == 0 || width <= 0 || height <= 0)
        {
            SpeedLine.Points = new PointCollection();
            SpeedDot.Visibility = Visibility.Collapsed;
            return;
        }

        var max = 0d;
        foreach (var sample in samples)
        {
            if (sample > max)
            {
                max = sample;
            }
        }

        if (max <= 0)
        {
            max = 1;
        }

        var points = new PointCollection(samples.Count);
        var last = samples.Count - 1;
        for (var index = 0; index < samples.Count; index++)
        {
            var x = last == 0 ? width - 3 : 2 + ((width - 4) * index / last);
            var y = (height - 3) - (samples[index] / max * (height - 6));
            points.Add(new Point(x, y));
        }

        SpeedLine.Points = points;
        var end = points[^1];
        Canvas.SetLeft(SpeedDot, end.X - 3);
        Canvas.SetTop(SpeedDot, end.Y - 3);
        SpeedDot.Visibility = Visibility.Visible;
    }

    /// <summary>The drop target, after the menu has shown it.</summary>
    public DropTargetWindow? DropTarget => _dropTarget;

    /// <summary>
    /// Text shown when a text-file read fails. Empty after a successful read.
    /// The menu shows this message. A failed read does not open the review and does not create tasks.
    /// </summary>
    public string ImportError { get; private set; } = "";

    /// <summary>
    /// Rejection report from the last confirmed import.
    /// Empty when every confirmed address was stored, and empty after cancel.
    /// </summary>
    public string ImportReport { get; private set; } = "";

    /// <summary>The last confirmed batch, including rejected addresses. Null until a confirmed import is applied.</summary>
    public BatchAddResult? LastImportBatch { get; private set; }

    /// <summary>
    /// Remembers the running transfer and the named pipe.
    /// Showing or hiding the drop target does not stop either one.
    /// </summary>
    public void AttachHost(IRunningTransfer engine, PipeServer pipe)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(pipe);
        _engine = engine;
        _pipe = pipe;
        _dropTarget?.AttachHost(engine, pipe);
    }

    /// <summary>Shows the drop target again after it was hidden.</summary>
    public void ShowDropTarget()
    {
        var target = EnsureDropTarget();
        target.ShowTarget();
    }

    /// <summary>
    /// Reads dropped text and passes each line through the Add URL intake.
    /// </summary>
    public DropIntakeResult AcceptTextDrop(IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var text = TextDrop.Read(data);
        var viewModel = _viewModel;
        if (viewModel is null || text is null)
        {
            return DropIntakeResult.Empty;
        }

        return viewModel.AcceptDroppedText(text);
    }

    /// <summary>
    /// Starts or stops clipboard capture from <see cref="AppSettings.CaptureExtensions"/>.
    /// An empty list turns watching off. Call this on the window thread.
    /// </summary>
    public void ApplyCaptureSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Dispatcher.VerifyAccess();
        _clipboard ??= new ClipboardWatcher(this, OnClipboardIntent);
        _clipboard.Apply(settings);
    }

    /// <summary>
    /// Runs <paramref name="text"/> through the clipboard decision when capture settings are applied.
    /// A match uses the add-download path. An empty capture list ignores the text.
    /// This method does not read the clipboard.
    /// </summary>
    public void AcceptClipboardText(string? text)
    {
        Dispatcher.VerifyAccess();
        _clipboard?.Consider(text);
    }

    /// <summary>True while the clipboard listener is attached.</summary>
    public bool IsClipboardWatching => _clipboard is { IsWatching: true };

    private void OnClipboardIntent(DownloadIntent intent)
    {
        _viewModel?.AcceptClipboardIntent(intent);
    }

    private void OnAddUrl(object sender, RoutedEventArgs e)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        var addUrl = viewModel.CreateAddUrl();
        var dialog = new AddUrlWindow(addUrl)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        if (!addUrl.Accepted)
        {
            return;
        }

        if (!addUrl.ShowFileInfo)
        {
            viewModel.CompleteSilentAdd(addUrl.AcceptedAddress);
            return;
        }

        viewModel.AddAddress = addUrl.AcceptedAddress;
        ShowFileInfo();
    }

    private void OnImportTextFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiText.Get("Import.Title"),
            Filter = UiText.Get("Import.FileFilter"),
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return;
        }

        var import = LoadTextImport(dialog.FileName);
        if (import is null)
        {
            if (ImportError.Length > 0)
            {
                MessageBox.Show(
                    ImportError,
                    UiText.Get("Import.Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            return;
        }

        var review = new ImportUrlsWindow(import)
        {
            Owner = this,
        };
        review.ShowDialog();
        ApplyTextImport(import);
        if (ImportReport.Length > 0)
        {
            MessageBox.Show(
                ImportReport,
                UiText.Get("Import.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Reads <paramref name="path"/> as UTF-8 and builds the review list.
    /// A read failure sets <see cref="ImportError"/> and returns null. No task is created.
    /// </summary>
    public ImportUrlsViewModel? LoadTextImport(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ImportError = "";
        ImportReport = "";
        LastImportBatch = null;
        var read = UrlExtractor.ReadFile(path);
        if (!read.Succeeded)
        {
            ImportError = UiText.Get("Import.ReadFailed");
            return null;
        }

        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return null;
        }

        return viewModel.CreateTextImport(read.Urls);
    }

    /// <summary>
    /// Queues downloads for a confirmed review through <see cref="BatchAddHandler"/>.
    /// Cancel leaves <see cref="ImportUrlsViewModel.Confirmed"/> false and this method returns without writing a task.
    /// A rejected address is kept on <see cref="ImportReport"/> and does not stop the accepted addresses.
    /// </summary>
    public void ApplyTextImport(ImportUrlsViewModel import)
    {
        ArgumentNullException.ThrowIfNull(import);
        LastImportBatch = null;
        ImportReport = "";
        if (!import.Confirmed)
        {
            return;
        }

        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        var result = viewModel.AcceptImportedAddresses(import.ConfirmedAddresses, import.SelectedQueue?.Id);
        LastImportBatch = result;
        ImportReport = FormatImportReport(result);
    }

    private static string FormatImportReport(BatchAddResult result)
    {
        if (result.Rejected.Count == 0)
        {
            return "";
        }

        var lines = new List<string> { UiText.Get("Import.RejectedSummary") };
        foreach (var rejected in result.Rejected)
        {
            lines.Add(rejected.Address);
            foreach (var key in rejected.ErrorKeys)
            {
                lines.Add(UiText.Get(key));
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        TextDrop.ApplyEffects(e);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        AcceptTextDrop(e.Data);
        e.Handled = true;
    }

    private void OnShowDropTarget(object sender, RoutedEventArgs e)
    {
        ShowDropTarget();
    }

    private void OnStopAll(object sender, RoutedEventArgs e)
    {
        _viewModel?.StopAll();
    }

    private void OnDeleteCompleted(object sender, RoutedEventArgs e)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            UiText.Get("DeleteCompleted.Confirm"),
            UiText.Get("Shell.DeleteCompleted"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        viewModel.DeleteCompleted();
    }

    private void OnStartQueue(object sender, RoutedEventArgs e)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        Guid? queueId = viewModel.SelectedNode is { Kind: TreeNodeKind.Queue, Id: Guid id } ? id : null;
        var started = viewModel.StartWaiting(queueId);
        if (started == 0)
        {
            MessageBox.Show(
                UiText.Get("Scheduler.NoneWaiting"),
                UiText.Get("Shell.StartQueue"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void OnShowScheduler(object sender, RoutedEventArgs e)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        var window = new SchedulerWindow(viewModel) { Owner = this };
        window.ShowDialog();
    }

    private void OnShowOptions(object sender, RoutedEventArgs e)
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        var window = new OptionsWindow(session.Settings, session.Remember, () => session.InstallBrowser(openChrome: true))
        {
            Owner = this,
        };
        window.ShowDialog();
    }

    private void OnInstallBrowser(object sender, RoutedEventArgs e)
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        var result = session.InstallBrowser(openChrome: true);
        MessageBox.Show(
            OptionsWindow.Describe(result),
            UiText.Get("Menu.InstallBrowser"),
            MessageBoxButton.OK,
            result.Status == BrowserInstallStatus.Ready ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            UiText.Get("About.Body"),
            UiText.Get("App.Title"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void BringForward()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Topmost = true;
        Activate();
        Topmost = false;
    }

    private void OnDroppedFileInfo(DownloadIntent intent)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        viewModel.AddAddress = intent.Url;
        ShowFileInfo(intent.Source, intent.SuggestedFileName);
    }

    private void OnJobOpened(object? sender, JobOpenedEventArgs e)
    {
        var model = _viewModel;
        if (model is null)
        {
            return;
        }

        var item = e.Item;
        var (job, segments) = model.ReadJob(item.Id);
        if (job.Id != item.Id)
        {
            return;
        }

        var details = new DownloadDetailsViewModel(item, job, segments, () => model.PauseJob(item.Id));
        var window = new DownloadDetailsWindow(details)
        {
            Owner = this,
        };
        CopyTheme(this, window);
        window.Show();
    }

    private static void CopyTheme(FrameworkElement source, FrameworkElement target)
    {
        foreach (var dictionary in source.Resources.MergedDictionaries)
        {
            var uri = dictionary.Source;
            if (uri is null)
            {
                continue;
            }

            var text = uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString;
            if (!text.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase)
                && !text.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            target.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
        }
    }

    private void ShowFileInfo()
    {
        ShowFileInfo(IntentSource.Manual);
    }

    private void ShowFileInfo(IntentSource source, string? suggestedFileName = null)
    {
        var viewModel = _viewModel;
        if (viewModel is null || !viewModel.CanShowDownloadInfo)
        {
            return;
        }

        var info = viewModel.CreateDownloadInfo(
            viewModel.AddAddress,
            queuePickerEnabled: viewModel.HasQueues,
            source: source,
            archiveReader: ArchiveReader(),
            suggestedFileName: suggestedFileName);
        var dialog = new DownloadInfoWindow(info)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        if (info.JobKept && info.Job is not null)
        {
            viewModel.ShowSavedJob(info.Job);
        }
    }

    private DropTargetWindow EnsureDropTarget()
    {
        if (_dropTarget is not null)
        {
            return _dropTarget;
        }

        var viewModel = _viewModel ?? throw new InvalidOperationException("The main window has no view model.");
        _dropTarget = new DropTargetWindow(viewModel, _engine, _pipe);
        return _dropTarget;
    }

    private HttpZipRangeReader ArchiveReader() => _archiveReader ??= new HttpZipRangeReader();

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        _speedTimer.Stop();
        _clipboard?.Dispose();
        _clipboard = null;
        _dropTarget?.ForceClose();
        _archiveReader?.Dispose();
        _archiveReader = null;
        base.OnClosed(e);
    }
}
