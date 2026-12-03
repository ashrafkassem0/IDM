using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;

namespace Idm.App.ViewModels;

/// <summary>
/// File name, description, category, and folder for one new download.
/// The suggested category comes from <see cref="CategoryMatcher"/>.
/// Changing the category replaces the suggested folder with that category's folder.
/// When <see cref="StartWhileDialogIsOpen"/> is set, opening the dialog starts the job.
/// Cancel stops that transfer and deletes the temporary job. The finished file stays on disk.
/// This type does not open a connection.
/// </summary>
public sealed class DownloadInfoViewModel : ObservableObject
{
    private readonly IReadOnlyList<Category> _categories;
    private readonly IReadOnlyList<DownloadQueue> _queues;
    private readonly IDownloadRepository _repository;
    private readonly IDownloadCoordinator _coordinator;
    private readonly bool _fileNameWasSupplied;
    private string _address;
    private string _fileName;
    private string _description;
    private string _suggestedFolder;
    private Category? _selectedCategory;
    private DownloadQueue? _selectedQueue;
    private bool _queuePickerEnabled;
    private bool _categoryChosen;
    private bool _fileNameEdited;
    private bool _opened;
    private bool _settled;
    private DownloadJob? _job;

    /// <summary>
    /// Prepares the dialog for <paramref name="address"/>.
    /// <paramref name="startWhileDialogIsOpen"/> starts the transfer when the dialog opens.
    /// <paramref name="queuePickerEnabled"/> stores <see cref="SelectedQueue"/> when the user downloads later.
    /// </summary>
    public DownloadInfoViewModel(
        string address,
        IReadOnlyList<Category> categories,
        IDownloadRepository repository,
        IDownloadCoordinator coordinator,
        IReadOnlyList<DownloadQueue>? queues = null,
        string? suggestedFileName = null,
        string? description = null,
        bool startWhileDialogIsOpen = true,
        bool queuePickerEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(coordinator);

        _categories = CopyCategories(categories);
        _queues = CopyQueues(queues);
        _repository = repository;
        _coordinator = coordinator;
        _address = address;
        _description = description ?? "";
        _fileNameWasSupplied = !string.IsNullOrWhiteSpace(suggestedFileName);
        _fileName = _fileNameWasSupplied
            ? suggestedFileName!.Trim()
            : FileNameFromAddress(address);
        _suggestedFolder = "";
        StartWhileDialogIsOpen = startWhileDialogIsOpen;
        _queuePickerEnabled = queuePickerEnabled;
        if (queuePickerEnabled)
        {
            foreach (var queue in _queues)
            {
                _selectedQueue = queue;
                break;
            }
        }

        ApplyMatch();
        StartCommand = new RelayCommand(ConfirmStart);
        DownloadLaterCommand = new RelayCommand(ConfirmLater);
    }

    /// <summary>Categories the user can choose. One of them is named General.</summary>
    public IReadOnlyList<Category> Categories => _categories;

    /// <summary>Queues shown when <see cref="QueuePickerEnabled"/> is set.</summary>
    public IReadOnlyList<DownloadQueue> Queues => _queues;

    /// <summary>
    /// When set, opening the dialog starts the transfer through <see cref="IDownloadCoordinator"/>.
    /// The Start button still starts a job that was not started on open.
    /// </summary>
    public bool StartWhileDialogIsOpen { get; set; }

    /// <summary>
    /// When set, Download later stores <see cref="SelectedQueue"/>.
    /// When clear, Download later still queues the job and does not assign a queue.
    /// </summary>
    public bool QueuePickerEnabled
    {
        get => _queuePickerEnabled;
        set
        {
            if (!SetProperty(ref _queuePickerEnabled, value))
            {
                return;
            }

            if (value && _selectedQueue is null)
            {
                foreach (var queue in _queues)
                {
                    SelectedQueue = queue;
                    break;
                }
            }
        }
    }

    /// <summary>Download address. An empty address does not create a job.</summary>
    public string Address
    {
        get => _address;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!SetProperty(ref _address, value) || _categoryChosen || _job is not null)
            {
                return;
            }

            ApplyMatch();
            if (!_fileNameEdited && !_fileNameWasSupplied)
            {
                UseSuggestedFileName(FileNameFromAddress(value));
            }
        }
    }

    /// <summary>Suggested file name. The user can replace it.</summary>
    public string FileName
    {
        get => _fileName;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _fileName, value))
            {
                _fileNameEdited = true;
            }
        }
    }

    /// <summary>Description shown in the dialog. It is not a column on the download row.</summary>
    public string Description
    {
        get => _description;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _description, value);
        }
    }

    /// <summary>Folder suggested for the file. Changing <see cref="SelectedCategory"/> replaces it.</summary>
    public string SuggestedFolder
    {
        get => _suggestedFolder;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _suggestedFolder, value);
        }
    }

    /// <summary>Category selected in the dialog. The folder follows this category.</summary>
    public Category? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (!SetProperty(ref _selectedCategory, value))
            {
                return;
            }

            _categoryChosen = true;
            if (value is not null)
            {
                SuggestedFolder = value.Folder;
            }
        }
    }

    /// <summary>Queue selected when <see cref="QueuePickerEnabled"/> is set.</summary>
    public DownloadQueue? SelectedQueue
    {
        get => _selectedQueue;
        set => SetProperty(ref _selectedQueue, value);
    }

    /// <summary>The temporary job, once this dialog has created one.</summary>
    public DownloadJob? Job => _job;

    /// <summary>True after Start or Download later kept the job. Cancel leaves this false.</summary>
    public bool JobKept { get; private set; }

    /// <summary>Starts the download and closes the dialog.</summary>
    public IRelayCommand StartCommand { get; }

    /// <summary>Queues the download and closes the dialog.</summary>
    public IRelayCommand DownloadLaterCommand { get; }

    /// <summary>Raised after Start or Download later so the window can close.</summary>
    public event Action? CloseRequested;

    /// <summary>
    /// True when <paramref name="categories"/> contains General, so the dialog can suggest a folder.
    /// </summary>
    public static bool CanSuggest(IReadOnlyList<Category>? categories)
    {
        if (categories is null)
        {
            return false;
        }

        foreach (var category in categories)
        {
            if (category is not null && category.Name.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Matches the category and, when the address is present, creates the job.
    /// When <see cref="StartWhileDialogIsOpen"/> is set, the job is started.
    /// </summary>
    public void Open()
    {
        if (_settled || _opened)
        {
            return;
        }

        _opened = true;
        if (!_categoryChosen)
        {
            ApplyMatch();
        }

        if (string.IsNullOrWhiteSpace(_address))
        {
            return;
        }

        EnsureJob();
        if (StartWhileDialogIsOpen && _job is { State: DownloadState.Created })
        {
            _coordinator.StartJob(_job);
        }
    }

    /// <summary>
    /// Confirms the dialog and starts the job when it is not already started.
    /// </summary>
    public void Start()
    {
        if (_settled || string.IsNullOrWhiteSpace(_address))
        {
            return;
        }

        EnsureJob();
        var job = _job ?? throw new InvalidOperationException("The download was not created.");
        ApplySelection(job);
        if (job.State is DownloadState.Created or DownloadState.Queued)
        {
            _coordinator.StartJob(job);
        }
        else
        {
            Save(job);
        }

        JobKept = true;
        _settled = true;
    }

    /// <summary>
    /// Stops a transfer that already started and stores the job as <see cref="DownloadState.Queued"/>.
    /// The selected queue is stored only when <see cref="QueuePickerEnabled"/> is set.
    /// </summary>
    public void DownloadLater()
    {
        if (_settled || string.IsNullOrWhiteSpace(_address))
        {
            return;
        }

        EnsureJob();
        var job = _job ?? throw new InvalidOperationException("The download was not created.");
        _coordinator.StopJob(job);
        if (QueuePickerEnabled && _selectedQueue is not null)
        {
            job.QueueId = _selectedQueue.Id;
        }

        ApplySelection(job);
        SetQueued(job);
        Save(job);
        JobKept = true;
        _settled = true;
    }

    /// <summary>
    /// Stops the transfer, deletes the temporary file, and removes the download row.
    /// A finished file at the final path is left on disk. A second call does nothing.
    /// </summary>
    public void Cancel()
    {
        if (_settled)
        {
            return;
        }

        _settled = true;
        JobKept = false;
        if (_job is null)
        {
            return;
        }

        _coordinator.StopJob(_job);
        _coordinator.DeleteJob(_job);
    }

    private void ConfirmStart()
    {
        if (_settled)
        {
            return;
        }

        Start();
        if (_settled)
        {
            CloseRequested?.Invoke();
        }
    }

    private void ConfirmLater()
    {
        if (_settled)
        {
            return;
        }

        DownloadLater();
        if (_settled)
        {
            CloseRequested?.Invoke();
        }
    }

    private void EnsureJob()
    {
        if (_job is not null)
        {
            return;
        }

        if (!_categoryChosen || _selectedCategory is null)
        {
            ApplyMatch();
        }

        var category = _selectedCategory ?? throw new InvalidOperationException("No category is selected.");
        var folder = FolderOrCategory(category);
        var fileName = ResolveFileName();
        var finalPath = Path.Combine(folder, fileName);
        var job = new DownloadJob(
            Guid.NewGuid(),
            _address.Trim(),
            tempPath: finalPath + ".part",
            finalPath: finalPath,
            protocol: ProtocolOf(_address),
            categoryId: category.Id);
        _repository.Add(job, []);
        _job = job;
    }

    private void ApplySelection(DownloadJob job)
    {
        var category = _selectedCategory;
        if (category is null && !_categoryChosen)
        {
            ApplyMatch();
            category = _selectedCategory;
        }

        if (category is not null)
        {
            var finalPath = Path.Combine(FolderOrCategory(category), ResolveFileName());
            job.FinalPath = finalPath;
            job.TempPath = finalPath + ".part";
            job.CategoryId = category.Id;
        }
    }

    private string FolderOrCategory(Category category)
    {
        return string.IsNullOrWhiteSpace(_suggestedFolder) ? category.Folder : _suggestedFolder;
    }

    private void Save(DownloadJob job)
    {
        var stored = _repository.GetById(job.Id);
        if (stored is null)
        {
            _repository.Add(job, []);
            return;
        }

        _repository.Update(job, stored.Value.Segments);
    }

    private void ApplyMatch()
    {
        var matched = CategoryMatcher.Match(_categories, _address);
        if (!ReferenceEquals(_selectedCategory, matched))
        {
            _selectedCategory = matched;
            OnPropertyChanged(nameof(SelectedCategory));
        }

        SuggestedFolder = matched.Folder;
    }

    private string ResolveFileName()
    {
        if (_fileNameEdited && !string.IsNullOrWhiteSpace(_fileName))
        {
            return SanitizeFileName(_fileName);
        }

        if (_fileNameWasSupplied && !string.IsNullOrWhiteSpace(_fileName))
        {
            return SanitizeFileName(_fileName);
        }

        var suggested = FileNameFromAddress(_address);
        if (string.IsNullOrWhiteSpace(suggested))
        {
            suggested = string.IsNullOrWhiteSpace(_fileName) ? "download" : _fileName;
        }

        return SanitizeFileName(suggested);
    }

    private void UseSuggestedFileName(string value)
    {
        SetProperty(ref _fileName, value);
    }

    /// <summary>
    /// Download later from a job the dialog already started has no reverse step in the state machine.
    /// The row is stored as queued because the user deferred the transfer.
    /// </summary>
    private static void SetQueued(DownloadJob job)
    {
        if (job.State == DownloadState.Queued)
        {
            return;
        }

        if (job.State == DownloadState.Created)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Queue);
            return;
        }

        job.State = DownloadState.Queued;
    }

    private static DownloadProtocol ProtocolOf(string address)
    {
        var text = address.Trim();
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Https;
        }

        if (text.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Ftp;
        }

        if (text.StartsWith("mms://", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Mms;
        }

        return DownloadProtocol.Http;
    }

    private static string FileNameFromAddress(string address)
    {
        var text = address.Trim();
        var end = text.Length;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is '?' or '#')
            {
                end = index;
                break;
            }
        }

        var start = 0;
        for (var index = 0; index < end; index++)
        {
            if (text[index] is '/' or '\\')
            {
                start = index + 1;
            }
        }

        if (start >= end)
        {
            return "";
        }

        return text[start..end];
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var characters = name.ToCharArray();
        var changed = false;
        for (var index = 0; index < characters.Length; index++)
        {
            if (Array.IndexOf(invalid, characters[index]) >= 0)
            {
                characters[index] = '_';
                changed = true;
            }
        }

        var sanitized = (changed ? new string(characters) : name).Trim();
        return sanitized.Length == 0 ? "download" : sanitized;
    }

    private static List<Category> CopyCategories(IReadOnlyList<Category> categories)
    {
        var copy = new List<Category>(categories.Count);
        foreach (var category in categories)
        {
            ArgumentNullException.ThrowIfNull(category);
            copy.Add(category);
        }

        if (copy.Count == 0)
        {
            throw new ArgumentException("At least one category is required.", nameof(categories));
        }

        return copy;
    }

    private static List<DownloadQueue> CopyQueues(IReadOnlyList<DownloadQueue>? queues)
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
}
