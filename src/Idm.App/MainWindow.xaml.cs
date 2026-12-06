using System.Windows;
using Idm.App.Intake;
using Idm.App.Themes;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Intake;
using Idm.Domain.Intake;
using Idm.Infrastructure.Ipc;

namespace Idm.App;

/// <summary>
/// Main window. Its data context is a <see cref="MainViewModel"/>.
/// Dropped text uses the same intake as Add URL. The drop target hides instead of closing.
/// </summary>
public partial class MainWindow : Window
{
    private MainViewModel? _viewModel;
    private DropTargetWindow? _dropTarget;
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
        ShowFileInfo(intent.Source);
    }

    private void ShowFileInfo()
    {
        ShowFileInfo(IntentSource.Manual);
    }

    private void ShowFileInfo(IntentSource source)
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
            archiveReader: ArchiveReader());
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
        _dropTarget?.ForceClose();
        _archiveReader?.Dispose();
        _archiveReader = null;
        base.OnClosed(e);
    }
}
