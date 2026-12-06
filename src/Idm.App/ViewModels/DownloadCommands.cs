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
/// Checked rows are run one job at a time. When none are checked, the commands use <see cref="SelectedJob"/>.
/// </summary>
public sealed class DownloadCommands
{
    private readonly IDownloadCoordinator _coordinator;
    private readonly bool _silentMode;
    private readonly RelayCommand _start;
    private readonly RelayCommand _stop;
    private readonly RelayCommand _delete;
    private DownloadJob? _selectedJob;
    private DownloadJob[] _checkedJobs = [];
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

    /// <summary>
    /// Jobs the row checkboxes selected.
    /// Start, stop, and delete run once for each job. An empty list falls back to <see cref="SelectedJob"/>.
    /// </summary>
    public void SetCheckedJobs(IReadOnlyList<DownloadJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var copy = new DownloadJob[jobs.Count];
        for (var index = 0; index < jobs.Count; index++)
        {
            var job = jobs[index];
            ArgumentNullException.ThrowIfNull(job);
            copy[index] = job;
        }

        _checkedJobs = copy;
        NotifySelection();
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
        foreach (var job in ActionJobs())
        {
            _coordinator.StartJob(job);
            JobChanged?.Invoke(job);
        }
    }

    private void StopSelected()
    {
        var jobs = ActionJobs();
        if (jobs.Length == 0)
        {
            if (_selectedQueueId is Guid queueId)
            {
                _coordinator.StopQueue(queueId);
            }

            return;
        }

        foreach (var job in jobs)
        {
            _coordinator.StopJob(job);
            JobChanged?.Invoke(job);
        }
    }

    private void DeleteSelected()
    {
        foreach (var job in ActionJobs())
        {
            _coordinator.DeleteJob(job);
            JobRemoved?.Invoke(job);
        }
    }

    private DownloadJob[] ActionJobs()
    {
        if (_checkedJobs.Length > 0)
        {
            return (DownloadJob[])_checkedJobs.Clone();
        }

        return _selectedJob is null ? [] : [_selectedJob];
    }

    private bool HasSelectedJob() => _selectedJob is not null || _checkedJobs.Length > 0;

    private bool HasStopTarget()
        => _selectedJob is not null || _checkedJobs.Length > 0 || _selectedQueueId is not null;

    private void NotifySelection()
    {
        _start.NotifyCanExecuteChanged();
        _stop.NotifyCanExecuteChanged();
        _delete.NotifyCanExecuteChanged();
    }
}
