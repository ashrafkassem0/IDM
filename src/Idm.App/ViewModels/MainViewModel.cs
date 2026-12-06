using System.Collections.ObjectModel;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Idm.App.Resources;
using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Idm.Domain.Queues;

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
    /// </summary>
    public MainViewModel(
        IDownloadRepository repository,
        IReadOnlyList<Category>? categories = null,
        IReadOnlyList<DownloadQueue>? queues = null,
        IDownloadCoordinator? coordinator = null,
        bool silentMode = false,
        IGrabberProjectRepository? grabberProjects = null)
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
            Jobs.Add(new DownloadItemViewModel(job, FindQueue(_queues, job.QueueId)));
        }

        Tree = BuildTree(_categories, _queues);
        if (grabberProjects is not null)
        {
            GrabberTreeNodes.AttachTo(Tree, grabberProjects);
        }

        CollectionViewSource.GetDefaultView(Jobs).Filter = IncludeJob;
        Progress = new DispatcherProgress(this);
    }

    /// <summary>Jobs loaded from storage, in repository order.</summary>
    public ObservableCollection<DownloadItemViewModel> Jobs { get; }

    /// <summary>Categories, then queues, then the grabber folder and its saved projects.</summary>
    public ObservableCollection<TreeNodeViewModel> Tree { get; }

    /// <summary>Add, start, stop, and delete commands bound by the main window.</summary>
    public DownloadCommands Commands { get; }

    /// <summary>
    /// The tree selection. A queue shows jobs with that queue id.
    /// A category shows jobs in that category. The grabber node shows every loaded job.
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

            Commands.SelectedQueueId = value is { Kind: TreeNodeKind.Queue, Id: Guid queueId }
                ? queueId
                : null;
            CollectionViewSource.GetDefaultView(Jobs).Refresh();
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
    /// </summary>
    public void ShowSavedJob(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (_jobsById.ContainsKey(job.Id))
        {
            _jobsById[job.Id] = job;
            OnJobChanged(job);
            return;
        }

        _jobsById.Add(job.Id, job);
        Jobs.Add(new DownloadItemViewModel(job, FindQueue(_queues, job.QueueId)));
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
            return;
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
        if (selected is null)
        {
            return true;
        }

        return selected.Kind switch
        {
            TreeNodeKind.Category => selected.Id is Guid categoryId && job.CategoryId == categoryId,
            TreeNodeKind.Queue => selected.Id is Guid queueId && job.QueueId == queueId,
            TreeNodeKind.GrabberProjects => true,
            TreeNodeKind.GrabberProject => true,
            _ => true,
        };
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

    private static ObservableCollection<TreeNodeViewModel> BuildTree(
        IReadOnlyList<Category> categories,
        IReadOnlyList<DownloadQueue> queues)
    {
        var nodes = new ObservableCollection<TreeNodeViewModel>();
        foreach (var category in categories)
        {
            ArgumentNullException.ThrowIfNull(category);
            nodes.Add(new TreeNodeViewModel(category.Name, TreeNodeKind.Category, category.Id));
        }

        foreach (var queue in queues)
        {
            nodes.Add(new TreeNodeViewModel(queue.Name, TreeNodeKind.Queue, queue.Id));
        }

        nodes.Add(new TreeNodeViewModel(
            UiText.Get("Tree.GrabberProjects"),
            TreeNodeKind.GrabberProjects,
            null,
            allowChildren: true));
        return nodes;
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
