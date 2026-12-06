using System.Windows;
using Idm.App.Intake;
using Idm.App.Resources;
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
    private MainViewModel? _viewModel;
    private DropTargetWindow? _dropTarget;
    private ClipboardWatcher? _clipboard;
    private IRunningTransfer? _engine;
    private PipeServer? _pipe;
    private HttpZipRangeReader? _archiveReader;

    /// <summary>Creates the window with an empty data context.</summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Creates the window and binds it to <paramref name="viewModel"/>.</summary>
    public MainWindow(MainViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = null;
            _viewModel.ShowDroppedFileInfo = null;
        }

        _viewModel = e.NewValue as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = () => ShowFileInfo(IntentSource.Manual);
            _viewModel.ShowDroppedFileInfo = OnDroppedFileInfo;
        }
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
        _clipboard?.Dispose();
        _clipboard = null;
        _dropTarget?.ForceClose();
        _archiveReader?.Dispose();
        _archiveReader = null;
        base.OnClosed(e);
    }
}
