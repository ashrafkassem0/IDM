using CommunityToolkit.Mvvm.Input;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Downloads;

namespace Idm.App.ViewModels;

/// <summary>
/// Add, start, stop, and delete for the main window.
/// Each command calls <see cref="IDownloadCoordinator"/>.
/// Start, stop, and delete stay disabled when nothing is selected, and they do not show an error dialog.
/// Add asks <see cref="SilentModePolicy"/> once. The other commands do not read silent mode.
/// </summary>
public sealed class DownloadCommands
{
    private readonly IDownloadCoordinator _coordinator;
    private readonly bool _silentMode;
    private readonly RelayCommand _start;
    private readonly RelayCommand _stop;
    private readonly RelayCommand _delete;
    private DownloadJob? _selectedJob;
    private Guid? _selectedQueueId;

    /// <summary>
    /// Creates commands that forward to <paramref name="coordinator"/>.
    /// <paramref name="silentMode"/> is <see cref="Idm.Domain.Settings.AppSettings.SilentMode"/>.
    /// </summary>
    public DownloadCommands(IDownloadCoordinator coordinator, bool silentMode = false)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        _coordinator = coordinator;
        _silentMode = silentMode;
        Add = new RelayCommand(AddDownload);
        _start = new RelayCommand(StartSelected, HasSelectedJob);
        _stop = new RelayCommand(StopSelected, HasStopTarget);
        _delete = new RelayCommand(DeleteSelected, HasSelectedJob);
    }

    /// <summary>Add a download. Enabled with or without a selection.</summary>
    public IRelayCommand Add { get; }

    /// <summary>
    /// Optional. The main window sets this to open the file-info dialog.
    /// Add invokes it only when <see cref="SilentModePolicy"/> shows that dialog.
    /// Add still notifies the coordinator when this is empty.
    /// </summary>
    public Action? ShowFileInfo { get; set; }

    /// <summary>
    /// Optional. Invoked when <see cref="SilentModePolicy"/> hides the file-info dialog.
    /// The owner records the suggested category folder and does not open a window.
    /// </summary>
    public Action? RecordSaveTarget { get; set; }

    /// <summary>Start the selected job. Disabled when no job is selected.</summary>
    public IRelayCommand Start => _start;

    /// <summary>
    /// Stop the selected job, or stop the selected queue when no job is selected.
    /// Disabled when neither is selected.
    /// </summary>
    public IRelayCommand Stop => _stop;

    /// <summary>Delete the selected job. Disabled when no job is selected.</summary>
    public IRelayCommand Delete => _delete;

    /// <summary>Raised after start or stop changes a job.</summary>
    public event Action<DownloadJob>? JobChanged;

    /// <summary>Raised after the coordinator removes a job.</summary>
    public event Action<DownloadJob>? JobRemoved;

    /// <summary>The job the list commands act on.</summary>
    public DownloadJob? SelectedJob
    {
        get => _selectedJob;
        set
        {
            if (ReferenceEquals(_selectedJob, value))
            {
                return;
            }

            _selectedJob = value;
            NotifySelection();
        }
    }

    /// <summary>The queue stop acts on when no job is selected.</summary>
    public Guid? SelectedQueueId
    {
        get => _selectedQueueId;
        set
        {
            if (_selectedQueueId == value)
            {
                return;
            }

            _selectedQueueId = value;
            NotifySelection();
        }
    }

    private void AddDownload()
    {
        _coordinator.AddJob();
        var dialogs = SilentModePolicy.Decide(_silentMode);
        if (!dialogs.ShowFileInfo)
        {
            RecordSaveTarget?.Invoke();
            return;
        }

        ShowFileInfo?.Invoke();
    }

    private void StartSelected()
    {
        var job = _selectedJob;
        if (job is null)
        {
            return;
        }

        _coordinator.StartJob(job);
        JobChanged?.Invoke(job);
    }

    private void StopSelected()
    {
        if (_selectedJob is null && _selectedQueueId is Guid queueId)
        {
            _coordinator.StopQueue(queueId);
            return;
        }

        var job = _selectedJob;
        if (job is null)
        {
            return;
        }

        _coordinator.StopJob(job);
        JobChanged?.Invoke(job);
    }

    private void DeleteSelected()
    {
        var job = _selectedJob;
        if (job is null)
        {
            return;
        }

        _coordinator.DeleteJob(job);
        JobRemoved?.Invoke(job);
    }

    private bool HasSelectedJob() => _selectedJob is not null;

    private bool HasStopTarget() => _selectedJob is not null || _selectedQueueId is not null;

    private void NotifySelection()
    {
        _start.NotifyCanExecuteChanged();
        _stop.NotifyCanExecuteChanged();
        _delete.NotifyCanExecuteChanged();
    }
}
