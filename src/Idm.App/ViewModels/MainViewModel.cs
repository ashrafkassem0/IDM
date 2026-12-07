using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Idm.App.Resources;
using Idm.App.Shell;
using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Idm.Domain.Queues;
using Idm.Domain.Settings;

namespace Idm.App.ViewModels;

/// <summary>
/// Jobs, categories, and queues for the main window.
/// Progress is posted to the dispatcher that created this object before any property changes.
/// The queue icon is derived from the queue.
/// Grabber projects fill the grabber folder when a grabber store is supplied.
/// Commands call <see cref="IDownloadCoordinator"/>.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly Dispatcher _dispatcher;
    private readonly IDownloadRepository _repository;
    private readonly IDownloadCoordinator _coordinator;
    private readonly bool _silentMode;
    private readonly IReadOnlyList<Category> _categories;
    private readonly IReadOnlyList<DownloadQueue> _queues;
    private readonly Dictionary<Guid, DownloadJob> _jobsById = [];
    private TreeNodeViewModel? _selectedNode;
    private DownloadItemViewModel? _selectedItem;
    private string _addAddress = "";
    private string _fileNameQuery = "";
    private int _activeConnections;
    private bool? _allVisibleChecked;
    private bool _suspendChecks;
    private string? _saveFolder;
    private long? _freeBytes;
    private string _freeSpaceText = "";
    private string _visibleSummary = "";

    /// <summary>
    /// Loads jobs from <paramref name="repository"/> and builds the tree from
    /// <paramref name="categories"/> and <paramref name="queues"/>.
    /// Call this on the window's thread so progress can be posted back to that dispatcher.
    /// <paramref name="coordinator"/> handles add, start, stop, and delete.
    /// When <paramref name="coordinator"/> is omitted, commands use <see cref="DownloadCoordinator"/>.
    /// <paramref name="silentMode"/> is <see cref="Idm.Domain.Settings.AppSettings.SilentMode"/>.
    /// Add asks that policy once. When the file-info dialog is hidden, the suggested category folder
    /// is recorded as the save target and no file-info window is requested.
    /// <paramref name="grabberProjects"/> fills the grabber folder. When it is omitted, that folder stays empty.
    /// <paramref name="settings"/> supplies the speed cap. A missing quota is shown as unlimited.
    /// </summary>
    public MainViewModel(
        IDownloadRepository repository,
        IReadOnlyList<Category>? categories = null,
        IReadOnlyList<DownloadQueue>? queues = null,
        IDownloadCoordinator? coordinator = null,
        bool silentMode = false,
        IGrabberProjectRepository? grabberProjects = null,
        AppSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _dispatcher = Dispatcher.CurrentDispatcher;
        _repository = repository;
        _coordinator = coordinator ?? new DownloadCoordinator(repository);
        _silentMode = silentMode;
        _categories = CopyCategories(categories);
        _queues = NormalizeQueues(queues);
        Commands = new DownloadCommands(_coordinator, _silentMode);
        Commands.JobChanged += OnJobChanged;
        Commands.JobRemoved += OnJobRemoved;
        Commands.RecordSaveTarget = () => RecordSuggestedCategoryFolder(IntentSource.Manual);

        Jobs = new ObservableCollection<DownloadItemViewModel>();
        foreach (var job in repository.List())
        {
            _jobsById.Add(job.Id, job);
            var item = new DownloadItemViewModel(job, FindQueue(_queues, job.QueueId));
            Watch(item);
            Jobs.Add(item);
        }

        var built = BuildSidebar(_categories, _queues);
        Tree = built.Nodes;
        AllDownloads = built.All;
        UnfinishedNode = built.Unfinished;
        FinishedNode = built.Finished;
        QueueCards = built.Queues;
        GrabberFolder = built.Grabber;
        if (grabberProjects is not null)
        {
            GrabberTreeNodes.AttachTo(Tree, grabberProjects);
        }

        RefreshCounts();
        Jobs.CollectionChanged += OnJobsChanged;
        CollectionViewSource.GetDefaultView(Jobs).Filter = IncludeJob;
        SpeedLimitText = FormatSpeedLimit(settings?.Quota);
        SelectedNode = AllDownloads;
        Progress = new DispatcherProgress(this);
    }

    /// <summary>Jobs loaded from storage, in repository order.</summary>
    public ObservableCollection<DownloadItemViewModel> Jobs { get; }

    /// <summary>All downloads, status rows, queues, then the grabber folder and its saved projects.</summary>
    public ObservableCollection<TreeNodeViewModel> Tree { get; }

    /// <summary>The all-downloads row. Its children are the loaded categories.</summary>
    public TreeNodeViewModel AllDownloads { get; }

    /// <summary>Downloads that are not completed.</summary>
    public TreeNodeViewModel UnfinishedNode { get; }

    /// <summary>Downloads whose state is completed.</summary>
    public TreeNodeViewModel FinishedNode { get; }

    /// <summary>Queue cards, in the order the queues were loaded.</summary>
    public IReadOnlyList<TreeNodeViewModel> QueueCards { get; }

    /// <summary>The grabber folder. Saved projects are its children.</summary>
    public TreeNodeViewModel GrabberFolder { get; }

    /// <summary>Add, start, stop, and delete commands bound by the main window.</summary>
    public DownloadCommands Commands { get; }

    /// <summary>Queues loaded for this window, in stored order.</summary>
    public IReadOnlyList<DownloadQueue> Queues => _queues;

    /// <summary>
    /// Raised after a stored job changes state.
    /// The download transport listens and opens or closes the connection.
    /// </summary>
    public event Action<DownloadJob>? JobUpdated;

    /// <summary>
    /// The sidebar selection. A queue shows jobs with that queue id.
    /// A category shows jobs in that category. All downloads, and the grabber node, show every loaded job.
    /// Unfinished and finished show jobs by completion.
    /// </summary>
    public TreeNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!SetProperty(ref _selectedNode, value))
            {
                return;
            }

            MarkSelected(value);
            Commands.SelectedQueueId = value is { Kind: TreeNodeKind.Queue, Id: Guid queueId }
                ? queueId
                : null;
            CollectionViewSource.GetDefaultView(Jobs).Refresh();
            SyncCheckedJobs();
            RefreshFreeSpace();
        }
    }

    /// <summary>The job selected in the list. Start, stop, and delete use it.</summary>
    public DownloadItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (!SetProperty(ref _selectedItem, value))
            {
                return;
            }

            Commands.SelectedJob = value is null ? null : _jobsById[value.Id];
        }
    }

    /// <summary>
    /// Progress reports from a download worker.
    /// A report from another thread is posted to the dispatcher before a job property changes.
    /// </summary>
    public IProgress<JobProgressUpdate> Progress { get; }

    /// <summary>True when a General category is loaded, so Add can open the file-info dialog.</summary>
    public bool CanShowDownloadInfo => DownloadInfoViewModel.CanSuggest(_categories);

    /// <summary>
    /// Address for Add. The file-info dialog edits it when that dialog is shown.
    /// Silent mode saves this address into the suggested category folder.
    /// </summary>
    public string AddAddress
    {
        get => _addAddress;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _addAddress = value;
        }
    }

    /// <summary>
    /// Category folder recorded when silent mode hides the file-info dialog.
    /// Null until Add runs while that dialog is hidden.
    /// </summary>
    public string? SaveTargetFolder { get; private set; }

    /// <summary>True when at least one queue was loaded.</summary>
    public bool HasQueues => _queues.Count > 0;

    /// <summary>
    /// Text that hides rows whose file name does not contain it.
    /// Blank shows every row the sidebar already allows.
    /// </summary>
    public string FileNameQuery
    {
        get => _fileNameQuery;
        set
        {
            value ??= "";
            if (!SetProperty(ref _fileNameQuery, value))
            {
                return;
            }

            CollectionViewSource.GetDefaultView(Jobs).Refresh();
            SyncCheckedJobs();
        }
    }

    /// <summary>
    /// Connections a model already counted. Zero until <see cref="ReportActiveConnections"/> stores one.
    /// Reading this does not open a connection.
    /// </summary>
    public int ActiveConnections => _activeConnections;

    /// <summary>Text of <see cref="ActiveConnections"/> for the badge.</summary>
    public string ConnectionBadgeText => _activeConnections.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Header checkbox. True checks every visible row. False clears those rows. Null means a mixed visible set.
    /// Hidden rows are left as they are.
    /// </summary>
    public bool? AllVisibleChecked
    {
        get => _allVisibleChecked;
        set
        {
            _suspendChecks = true;
            try
            {
                var check = value == true;
                foreach (var item in VisibleJobs())
                {
                    item.IsChecked = check;
                }
            }
            finally
            {
                _suspendChecks = false;
            }

            SyncCheckedJobs();
        }
    }

    /// <summary>Speed cap from settings, or unlimited when the quota is off.</summary>
    public string SpeedLimitText { get; }

    /// <summary>Free space on the save folder's drive. A missing folder is a dash.</summary>
    public string FreeSpaceText => _freeSpaceText;

    /// <summary>Counts of the rows the grid is showing.</summary>
    public string VisibleSummary => _visibleSummary;

    /// <summary>Folder whose drive supplies <see cref="FreeSpaceText"/>. Null when no category folder is loaded.</summary>
    public string? SaveFolder => _saveFolder;

    /// <summary>Bytes read from <see cref="SaveFolder"/>'s drive. Null when that drive cannot be read.</summary>
    public long? FreeBytes => _freeBytes;

    /// <summary>
    /// Stores <paramref name="count"/> for the connection badge.
    /// This does not open a connection.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    public void ReportActiveConnections(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Active connections cannot be negative.");
        }

        if (SetProperty(ref _activeConnections, count))
        {
            OnPropertyChanged(nameof(ConnectionBadgeText));
        }
    }

    /// <summary>
    /// Copies measured speeds onto downloading rows.
    /// A missing or non-positive speed leaves that row's speed as a dash.
    /// This does not open a connection.
    /// </summary>
    public void ApplyJobSpeeds(IReadOnlyDictionary<Guid, double> bytesPerSecond)
    {
        ArgumentNullException.ThrowIfNull(bytesPerSecond);
        foreach (var item in Jobs)
        {
            if (item.State == DownloadState.Downloading
                && bytesPerSecond.TryGetValue(item.Id, out var rate)
                && rate > 0)
            {
                item.ApplyMeasuredSpeed(rate);
            }
            else
            {
                item.ApplyMeasuredSpeed(null);
            }
        }
    }

    /// <summary>Reads free space again from the save folder's drive.</summary>
    public void RefreshFreeSpace()
    {
        var folder = CurrentSaveFolder();
        var bytes = DiskFreeSpace.AvailableBytes(folder);
        var amount = bytes is long value ? ByteText.Format(value) : UiText.Get("Shell.SpeedUnknown");
        var text = string.Format(CultureInfo.InvariantCulture, UiText.Get("Grid.FreeSpace"), amount);
        if (_saveFolder != folder)
        {
            _saveFolder = folder;
            OnPropertyChanged(nameof(SaveFolder));
        }

        if (_freeBytes != bytes)
        {
            _freeBytes = bytes;
            OnPropertyChanged(nameof(FreeBytes));
        }

        if (_freeSpaceText != text)
        {
            _freeSpaceText = text;
            OnPropertyChanged(nameof(FreeSpaceText));
        }
    }

    /// <summary>
    /// Called for each accepted drop or clipboard address when silent mode is off.
    /// The owner opens the file-info dialog. A rejected address never reaches this callback.
    /// </summary>
    public Action<DownloadIntent>? ShowDroppedFileInfo { get; set; }

    /// <summary>
    /// Builds the Add URL dialog. Confirming it checks the address.
    /// A rejected address is reported with resource keys and does not insert a row.
    /// </summary>
    public AddUrlViewModel CreateAddUrl()
    {
        return new AddUrlViewModel(new AddDownloadHandler(_repository), _silentMode);
    }

    /// <summary>
    /// Accepts dropped text through the Add URL intake.
    /// Each non-blank line is one <see cref="IntentSource.DragDrop"/> intent.
    /// A blank or rejected line does not cancel the other lines.
    /// Silent mode saves each accepted address. Otherwise <see cref="ShowDroppedFileInfo"/> is called.
    /// </summary>
    public DropIntakeResult AcceptDroppedText(string? text)
    {
        var result = DropIntake.Read(text, _silentMode, new AddDownloadHandler(_repository));
        var dialogs = new List<DownloadIntent>();
        foreach (var decision in result.Lines)
        {
            if (!decision.Succeeded || decision.Intent is null || decision.Dialogs is null)
            {
                continue;
            }

            if (!decision.Dialogs.ShowFileInfo)
            {
                CompleteSilentAdd(decision.Intent.Url, decision.Intent.Source);
                continue;
            }

            dialogs.Add(decision.Intent);
        }

        var showFileInfo = ShowDroppedFileInfo;
        if (showFileInfo is null)
        {
            return result;
        }

        foreach (var intent in dialogs)
        {
            showFileInfo(intent);
        }

        return result;
    }

    /// <summary>
    /// Opens the add-download path for one clipboard intent.
    /// The address is checked with <see cref="AddDownloadHandler"/>, the same path as Add URL.
    /// Silent mode saves it. Otherwise <see cref="ShowDroppedFileInfo"/> is called.
    /// A rejected address does not insert a row and does not open a dialog.
    /// </summary>
    public void AcceptClipboardIntent(DownloadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        var decision = new AddDownloadHandler(_repository).Evaluate(intent, _silentMode);
        if (!decision.Succeeded || decision.Intent is null || decision.Dialogs is null)
        {
            return;
        }

        if (!decision.Dialogs.ShowFileInfo)
        {
            CompleteSilentAdd(decision.Intent.Url, decision.Intent.Source);
            return;
        }

        ShowDroppedFileInfo?.Invoke(decision.Intent);
    }

    /// <summary>
    /// Starts a browser capture immediately and brings the main window forward.
    /// An address that is already paused, queued, or failed is resumed instead of added again.
    /// Returns an error when no job was started. This method does not open the file-info dialog.
    /// </summary>
    public string? AcceptBrowserDownload(DownloadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        var decision = new AddDownloadHandler(_repository).Evaluate(intent, silentMode: true);
        if (!decision.Succeeded || decision.Intent is null)
        {
            return "The address was rejected.";
        }

        var url = decision.Intent.Url;
        foreach (var existing in _jobsById.Values.ToArray())
        {
            if (!string.Equals(existing.Url, url, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (existing.State is DownloadState.Completed)
            {
                continue;
            }

            if (existing.State is DownloadState.Paused or DownloadState.Failed or DownloadState.Queued or DownloadState.Created)
            {
                _coordinator.StartJob(existing);
                OnJobChanged(existing);
            }

            BrowserDownloadStarted?.Invoke();
            return null;
        }

        if (!CanShowDownloadInfo)
        {
            return "No download category is available.";
        }

        CompleteSilentAdd(url, decision.Intent.Source);
        var started = false;
        foreach (var existing in _jobsById.Values)
        {
            if (string.Equals(existing.Url, url, StringComparison.OrdinalIgnoreCase))
            {
                started = true;
                break;
            }
        }

        if (!started)
        {
            return "The download was not created.";
        }

        BrowserDownloadStarted?.Invoke();
        return null;
    }

    /// <summary>Raised after a browser capture starts or resumes a job.</summary>
    public Action? BrowserDownloadStarted { get; set; }

    /// <summary>
    /// Builds the text-file review. Confirm records the remaining lines and does not insert a row.
    /// The queue list is the one loaded for this window.
    /// </summary>
    public ImportUrlsViewModel CreateTextImport(IReadOnlyList<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        return new ImportUrlsViewModel(addresses, _queues);
    }

    /// <summary>
    /// Adds a confirmed batch to <paramref name="queueId"/> through <see cref="BatchAddHandler"/>.
    /// Each address is checked as <see cref="IntentSource.Batch"/>. A rejected address stays on the
    /// result and does not stop the others. Transfer is not started, even though a single add would
    /// start immediately. This method does not open the import window.
    /// </summary>
    public BatchAddResult AcceptImportedAddresses(IReadOnlyList<string> addresses, Guid? queueId)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        if (!CanShowDownloadInfo)
        {
            return new BatchAddResult(immediateStartRequested: true, [], []);
        }

        var result = new BatchAddHandler(_repository).Add(
            addresses,
            queueId,
            _categories,
            startImmediately: true);
        foreach (var job in result.Jobs)
        {
            ShowSavedJob(job);
        }

        return result;
    }

    /// <summary>
    /// Saves <paramref name="acceptedAddress"/> into the suggested category folder.
    /// Used when silent mode hides the file-info dialog. This method does not open a window.
    /// <paramref name="source"/> is the intake origin stored on the created intent.
    /// </summary>
    public void CompleteSilentAdd(string acceptedAddress, IntentSource source = IntentSource.Manual)
    {
        ArgumentNullException.ThrowIfNull(acceptedAddress);
        AddAddress = acceptedAddress;
        RecordSuggestedCategoryFolder(source);
    }

    /// <summary>
    /// Builds the file-info dialog for <paramref name="address"/>.
    /// The dialog uses this window's categories, queues, and download store.
    /// <paramref name="source"/> is the intake origin stored on the created intent.
    /// <paramref name="archiveReader"/> loads ZIP names in the dialog. Null skips that preview.
    /// <paramref name="suggestedFileName"/> is the initial file name in the existing dialog. The user can replace it.
    /// </summary>
    public DownloadInfoViewModel CreateDownloadInfo(
        string address,
        bool startWhileDialogIsOpen = true,
        bool queuePickerEnabled = false,
        IntentSource source = IntentSource.Manual,
        IZipRangeReader? archiveReader = null,
        string? suggestedFileName = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        return new DownloadInfoViewModel(
            address,
            _categories,
            _repository,
            _coordinator,
            _queues,
            suggestedFileName: suggestedFileName,
            startWhileDialogIsOpen: startWhileDialogIsOpen,
            queuePickerEnabled: queuePickerEnabled,
            source: source,
            archiveReader: archiveReader);
    }

    /// <summary>
    /// Shows a job the file-info dialog kept. Call this on the window thread.
    /// The new row is selected so start, stop, and delete apply to it.
    /// </summary>
    public void ShowSavedJob(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (_jobsById.ContainsKey(job.Id))
        {
            _jobsById[job.Id] = job;
            SelectJob(job.Id);
            OnJobChanged(job);
            return;
        }

        _jobsById.Add(job.Id, job);
        var item = new DownloadItemViewModel(job, FindQueue(_queues, job.QueueId));
        Watch(item);
        Jobs.Add(item);
        SelectedItem = item;
        OnJobChanged(job);
    }

    /// <summary>
    /// Refreshes the row for <paramref name="job"/> after a transfer changes it.
    /// Call this on the window thread.
    /// </summary>
    public void ShowJobUpdate(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!_jobsById.ContainsKey(job.Id))
        {
            return;
        }

        _jobsById[job.Id] = job;
        OnJobChanged(job);
        Progress.Report(new JobProgressUpdate(
            job.Id,
            job.ReceivedBytes,
            job.TotalBytes > 0 ? job.TotalBytes : null));
    }

    /// <summary>
    /// Starts every created, queued, paused, or failed job.
    /// When <paramref name="queueId"/> is set, only jobs in that queue are started.
    /// </summary>
    public int StartWaiting(Guid? queueId)
    {
        var started = 0;
        foreach (var job in _jobsById.Values.ToArray())
        {
            if (queueId is Guid id && job.QueueId != id)
            {
                continue;
            }

            if (job.State is not (DownloadState.Created or DownloadState.Queued or DownloadState.Paused or DownloadState.Failed))
            {
                continue;
            }

            _coordinator.StartJob(job);
            OnJobChanged(job);
            if (job.State == DownloadState.Resolving)
            {
                started++;
            }
        }

        return started;
    }

    /// <summary>Pauses every job that is resolving or downloading.</summary>
    public int StopAll()
    {
        var stopped = 0;
        foreach (var job in _jobsById.Values.ToArray())
        {
            if (job.State is not (DownloadState.Downloading or DownloadState.Resolving))
            {
                continue;
            }

            _coordinator.StopJob(job);
            OnJobChanged(job);
            stopped++;
        }

        return stopped;
    }

    /// <summary>
    /// Removes every completed job from the list and deletes its temporary file.
    /// The finished file stays on disk.
    /// </summary>
    public int DeleteCompleted()
    {
        var removed = 0;
        foreach (var job in _jobsById.Values.ToArray())
        {
            if (job.State != DownloadState.Completed)
            {
                continue;
            }

            _coordinator.DeleteJob(job);
            OnJobRemoved(job);
            removed++;
        }

        RefreshCounts();
        return removed;
    }

    /// <summary>
    /// Starts jobs left in resolving or downloading by a previous process.
    /// A paused job stays paused.
    /// </summary>
    public void ResumeInterrupted()
    {
        foreach (var job in _jobsById.Values.ToArray())
        {
            if (job.State is not (DownloadState.Downloading or DownloadState.Resolving))
            {
                continue;
            }

            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Pause);
            _coordinator.StartJob(job);
            OnJobChanged(job);
        }
    }

    /// <summary>
    /// The stored job and the segments that belong to it.
    /// Segments stored for another download are left out.
    /// A repository that cannot load one job yields an empty segment list.
    /// This does not open a connection.
    /// </summary>
    /// <exception cref="ArgumentException">The list does not contain <paramref name="id"/>.</exception>
    public (DownloadJob Job, IReadOnlyList<Segment> Segments) ReadJob(Guid id)
    {
        if (!_jobsById.TryGetValue(id, out var job))
        {
            throw new ArgumentException("The list does not contain that download.", nameof(id));
        }

        return (job, LoadSegments(id));
    }

    /// <summary>
    /// Pauses <paramref name="id"/> through the same stop the toolbar uses for one job.
    /// Other rows stay as they are. The row is not removed.
    /// </summary>
    public void PauseJob(Guid id)
    {
        if (!_jobsById.TryGetValue(id, out var job))
        {
            return;
        }

        _coordinator.StopJob(job);
        OnJobChanged(job);
    }

    private IReadOnlyList<Segment> LoadSegments(Guid id)
    {
        try
        {
            var stored = _repository.GetById(id);
            if (stored is null)
            {
                return [];
            }

            return SegmentsOf(id, stored.Value.Segments);
        }
        catch (NotSupportedException)
        {
            return [];
        }
    }

    private static List<Segment> SegmentsOf(Guid id, IReadOnlyList<Segment> segments)
    {
        var owned = new List<Segment>(segments.Count);
        foreach (var segment in segments)
        {
            if (segment is not null && segment.DownloadId == id)
            {
                owned.Add(segment);
            }
        }

        return owned;
    }

    /// <summary>
    /// Records the suggested category folder as the save target.
    /// When <see cref="AddAddress"/> is present, the job is kept with its final path in that folder.
    /// This method does not construct a window.
    /// </summary>
    private void RecordSuggestedCategoryFolder(IntentSource source)
    {
        if (!CanShowDownloadInfo)
        {
            return;
        }

        var info = CreateDownloadInfo(
            _addAddress,
            startWhileDialogIsOpen: false,
            queuePickerEnabled: HasQueues,
            source: source);
        SaveTargetFolder = info.SuggestedFolder;
        if (string.IsNullOrWhiteSpace(_addAddress))
        {
            return;
        }

        info.Start();
        if (info.JobKept && info.Job is not null)
        {
            ShowSavedJob(info.Job);
        }
    }

    private void OnJobChanged(DownloadJob job)
    {
        foreach (var item in Jobs)
        {
            if (item.Id != job.Id)
            {
                continue;
            }

            item.ApplyState(job.State);
            RefreshCounts();
            CollectionViewSource.GetDefaultView(Jobs).Refresh();
            SyncCheckedJobs();
            JobUpdated?.Invoke(job);
            return;
        }
    }

    private void SelectJob(Guid id)
    {
        foreach (var item in Jobs)
        {
            if (item.Id == id)
            {
                SelectedItem = item;
                return;
            }
        }
    }

    private void OnJobRemoved(DownloadJob job)
    {
        DownloadItemViewModel? match = null;
        foreach (var item in Jobs)
        {
            if (item.Id == job.Id)
            {
                match = item;
                break;
            }
        }

        if (match is null)
        {
            return;
        }

        if (ReferenceEquals(_selectedItem, match))
        {
            SelectedItem = null;
        }

        Jobs.Remove(match);
        _jobsById.Remove(job.Id);
    }

    private bool IncludeJob(object item)
    {
        if (item is not DownloadItemViewModel job)
        {
            return false;
        }

        var selected = _selectedNode;
        var visible = selected is null
            || SidebarMembership.Visible(
                selected.Kind,
                selected.Id,
                new SidebarJob(job.CategoryId, job.QueueId, job.State));
        if (!visible)
        {
            return false;
        }

        var query = _fileNameQuery.Trim();
        return query.Length == 0
            || job.FileName.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void OnJobsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (var entry in e.OldItems)
            {
                if (entry is DownloadItemViewModel oldItem)
                {
                    oldItem.PropertyChanged -= OnItemPropertyChanged;
                }
            }
        }

        if (e.NewItems is not null)
        {
            foreach (var entry in e.NewItems)
            {
                if (entry is DownloadItemViewModel newItem)
                {
                    Watch(newItem);
                }
            }
        }

        RefreshCounts();
        SyncCheckedJobs();
    }

    private void Watch(DownloadItemViewModel item)
    {
        item.PropertyChanged += OnItemPropertyChanged;
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suspendChecks || e.PropertyName != nameof(DownloadItemViewModel.IsChecked))
        {
            return;
        }

        SyncCheckedJobs();
    }

    private void SyncCheckedJobs()
    {
        var jobs = new List<DownloadJob>();
        var visible = 0;
        var checkedCount = 0;
        foreach (var item in VisibleJobs())
        {
            visible++;
            if (!item.IsChecked)
            {
                continue;
            }

            checkedCount++;
            if (_jobsById.TryGetValue(item.Id, out var job))
            {
                jobs.Add(job);
            }
        }

        Commands.SetCheckedJobs(jobs);
        bool? flag = visible > 0 && checkedCount == visible
            ? true
            : checkedCount > 0
                ? null
                : false;
        if (_allVisibleChecked != flag)
        {
            _allVisibleChecked = flag;
            OnPropertyChanged(nameof(AllVisibleChecked));
        }

        RefreshSummary();
    }

    private void RefreshSummary()
    {
        var total = 0;
        var completed = 0;
        var active = 0;
        var scheduled = 0;
        var paused = 0;
        foreach (var item in VisibleJobs())
        {
            total++;
            switch (item.StatusKind)
            {
                case RowStatusKind.Completed:
                    completed++;
                    break;
                case RowStatusKind.Downloading:
                    active++;
                    break;
                case RowStatusKind.Scheduled:
                    scheduled++;
                    break;
                case RowStatusKind.Paused:
                    paused++;
                    break;
            }
        }

        var text = string.Format(
            CultureInfo.InvariantCulture,
            UiText.Get("Grid.Summary"),
            total,
            completed,
            active,
            scheduled,
            paused);
        if (_visibleSummary == text)
        {
            return;
        }

        _visibleSummary = text;
        OnPropertyChanged(nameof(VisibleSummary));
    }

    private List<DownloadItemViewModel> VisibleJobs()
    {
        var visible = new List<DownloadItemViewModel>();
        foreach (var item in CollectionViewSource.GetDefaultView(Jobs))
        {
            if (item is DownloadItemViewModel job)
            {
                visible.Add(job);
            }
        }

        return visible;
    }

    private string? CurrentSaveFolder()
    {
        if (_selectedNode is { Kind: TreeNodeKind.Category, Id: Guid id })
        {
            foreach (var category in _categories)
            {
                if (category.Id == id)
                {
                    return category.Folder;
                }
            }
        }

        return _categories.Count == 0 ? null : _categories[0].Folder;
    }

    private static string FormatSpeedLimit(Quota? quota)
    {
        var value = quota is null
            ? UiText.Get("Grid.Unlimited")
            : SessionSpeed.Format(quota.AmountBytes / quota.Window.TotalSeconds);
        return string.Format(CultureInfo.InvariantCulture, UiText.Get("Grid.SpeedLimit"), value);
    }

    private void RefreshCounts()
    {
        var jobs = new List<SidebarJob>(Jobs.Count);
        foreach (var job in Jobs)
        {
            jobs.Add(new SidebarJob(job.CategoryId, job.QueueId, job.State));
        }

        foreach (var node in Flatten(Tree))
        {
            node.ApplyJobs(jobs);
        }
    }

    private void MarkSelected(TreeNodeViewModel? selected)
    {
        foreach (var node in Flatten(Tree))
        {
            node.IsSelected = ReferenceEquals(node, selected);
        }
    }

    private static IEnumerable<TreeNodeViewModel> Flatten(IEnumerable<TreeNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (node.Children is null)
            {
                continue;
            }

            foreach (var child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    private void ApplyProgress(JobProgressUpdate update)
    {
        foreach (var job in Jobs)
        {
            if (job.Id != update.JobId)
            {
                continue;
            }

            job.Apply(update.ReceivedBytes, update.TotalBytes);
            return;
        }
    }

    private static List<Category> CopyCategories(IReadOnlyList<Category>? categories)
    {
        var copy = new List<Category>(categories?.Count ?? 0);
        if (categories is null)
        {
            return copy;
        }

        foreach (var category in categories)
        {
            ArgumentNullException.ThrowIfNull(category);
            copy.Add(category);
        }

        return copy;
    }

    private static List<DownloadQueue> NormalizeQueues(IReadOnlyList<DownloadQueue>? queues)
    {
        var copy = new List<DownloadQueue>(queues?.Count ?? 0);
        if (queues is null)
        {
            return copy;
        }

        foreach (var queue in queues)
        {
            ArgumentNullException.ThrowIfNull(queue);
            copy.Add(queue);
        }

        return copy;
    }

    private static DownloadQueue? FindQueue(IReadOnlyList<DownloadQueue> queues, Guid? queueId)
    {
        if (queueId is not Guid id)
        {
            return null;
        }

        foreach (var queue in queues)
        {
            if (queue.Id == id)
            {
                return queue;
            }
        }

        return null;
    }

    private readonly record struct SidebarNodes(
        ObservableCollection<TreeNodeViewModel> Nodes,
        TreeNodeViewModel All,
        TreeNodeViewModel Unfinished,
        TreeNodeViewModel Finished,
        IReadOnlyList<TreeNodeViewModel> Queues,
        TreeNodeViewModel Grabber);

    private static SidebarNodes BuildSidebar(
        IReadOnlyList<Category> categories,
        IReadOnlyList<DownloadQueue> queues)
    {
        var all = new TreeNodeViewModel(
            UiText.Get("Tree.All"),
            TreeNodeKind.All,
            id: null,
            allowChildren: true,
            icon: CategoryGlyph.Folder);
        foreach (var category in categories)
        {
            ArgumentNullException.ThrowIfNull(category);
            all.Children!.Add(new TreeNodeViewModel(
                category.Name,
                TreeNodeKind.Category,
                category.Id,
                icon: CategoryGlyph.ForExtensions(category.Extensions)));
        }

        var unfinished = new TreeNodeViewModel(
            UiText.Get("Tree.Unfinished"),
            TreeNodeKind.Unfinished,
            id: null,
            icon: CategoryGlyph.Download);
        var finished = new TreeNodeViewModel(
            UiText.Get("Tree.Finished"),
            TreeNodeKind.Finished,
            id: null,
            icon: CategoryGlyph.Check);
        var queueNodes = new List<TreeNodeViewModel>(queues.Count);
        foreach (var queue in queues)
        {
            queueNodes.Add(new TreeNodeViewModel(
                queue.Name,
                TreeNodeKind.Queue,
                queue.Id,
                scheduleStart: queue.StartAt));
        }

        var grabber = new TreeNodeViewModel(
            UiText.Get("Tree.GrabberProjects"),
            TreeNodeKind.GrabberProjects,
            id: null,
            allowChildren: true,
            icon: CategoryGlyph.Folder);

        var nodes = new ObservableCollection<TreeNodeViewModel> { all, unfinished, finished };
        foreach (var queue in queueNodes)
        {
            nodes.Add(queue);
        }

        nodes.Add(grabber);
        return new SidebarNodes(nodes, all, unfinished, finished, queueNodes, grabber);
    }

    private sealed class DispatcherProgress : IProgress<JobProgressUpdate>
    {
        private readonly MainViewModel _owner;

        public DispatcherProgress(MainViewModel owner)
        {
            _owner = owner;
        }

        public void Report(JobProgressUpdate value)
        {
            var dispatcher = _owner._dispatcher;
            if (dispatcher.CheckAccess())
            {
                _owner.ApplyProgress(value);
                return;
            }

            // The worker only queues the update. It does not read or write a control.
            _ = dispatcher.InvokeAsync(() => _owner.ApplyProgress(value));
        }
    }
}
