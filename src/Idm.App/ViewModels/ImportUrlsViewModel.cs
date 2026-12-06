using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Idm.Domain.Queues;

namespace Idm.App.ViewModels;

/// <summary>
/// Editable list of addresses imported from a text file, and the queue that will receive them.
/// Confirm records every remaining non-blank line and does not write a job.
/// The owner adds that list with <see cref="Idm.Application.Intake.BatchAddHandler"/>.
/// Cancel leaves <see cref="Confirmed"/> false. This type does not open a window and does not write a job.
/// </summary>
public sealed class ImportUrlsViewModel : ObservableObject
{
    private readonly List<DownloadQueue> _queues;
    private DownloadQueue? _selectedQueue;
    private string _errorText = "";

    /// <summary>
    /// Creates one editable line per address.
    /// <paramref name="queues"/> are the queues the user can pick. The first one is selected.
    /// When the list is empty, <see cref="QueuePickerEnabled"/> is false and no queue is selected.
    /// </summary>
    public ImportUrlsViewModel(IReadOnlyList<string> addresses, IReadOnlyList<DownloadQueue>? queues = null)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        _queues = CopyQueues(queues);
        if (_queues.Count > 0)
        {
            _selectedQueue = _queues[0];
        }

        Lines = new ObservableCollection<ImportUrlLine>();
        foreach (var address in addresses)
        {
            ArgumentNullException.ThrowIfNull(address);
            Lines.Add(new ImportUrlLine(address, Remove));
        }

        ConfirmCommand = new RelayCommand(Confirm);
        CancelCommand = new RelayCommand(Cancel);
    }

    /// <summary>Addresses the user can edit or delete.</summary>
    public ObservableCollection<ImportUrlLine> Lines { get; }

    /// <summary>Queues the user can choose. Empty when the main window loaded none.</summary>
    public IReadOnlyList<DownloadQueue> Queues => _queues;

    /// <summary>True when <see cref="Queues"/> has at least one queue, so the picker is shown.</summary>
    public bool QueuePickerEnabled => _queues.Count > 0;

    /// <summary>Queue selected for the batch. Null when no queue was loaded.</summary>
    public DownloadQueue? SelectedQueue
    {
        get => _selectedQueue;
        set => SetProperty(ref _selectedQueue, value);
    }

    /// <summary>Resource text for a rejected line. Empty when the list has not been rejected.</summary>
    public string ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>True after Confirm records the remaining lines.</summary>
    public bool Confirmed { get; private set; }

    /// <summary>
    /// Trimmed non-blank addresses Confirm recorded, including addresses the URL check may still reject.
    /// Empty until then, and empty after Cancel.
    /// </summary>
    public IReadOnlyList<string> ConfirmedAddresses { get; private set; } = [];

    /// <summary>Records the remaining lines. The owner creates the downloads after this succeeds.</summary>
    public IRelayCommand ConfirmCommand { get; }

    /// <summary>Closes the review without accepting any line.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Raised when the window should close.</summary>
    public event Action? CloseRequested;

    private void Confirm()
    {
        var accepted = new List<string>();
        foreach (var line in Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Address))
            {
                continue;
            }

            accepted.Add(line.Address.Trim());
        }

        Confirmed = true;
        ConfirmedAddresses = accepted;
        ErrorText = "";
        CloseRequested?.Invoke();
    }

    private void Cancel()
    {
        Confirmed = false;
        ConfirmedAddresses = [];
        CloseRequested?.Invoke();
    }

    private void Remove(ImportUrlLine line)
    {
        Lines.Remove(line);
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

/// <summary>
/// One address row in the import review.
/// Delete removes the row. Editing <see cref="Address"/> does not create a download.
/// </summary>
public sealed class ImportUrlLine : ObservableObject
{
    private readonly Action<ImportUrlLine> _remove;
    private string _address;

    /// <summary>Creates a row whose delete action is <paramref name="remove"/>.</summary>
    public ImportUrlLine(string address, Action<ImportUrlLine> remove)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(remove);
        _address = address;
        _remove = remove;
        DeleteCommand = new RelayCommand(Delete);
    }

    /// <summary>The address shown in the row. The user can change it before confirm.</summary>
    public string Address
    {
        get => _address;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _address, value);
        }
    }

    /// <summary>Removes this row from the review list.</summary>
    public IRelayCommand DeleteCommand { get; }

    private void Delete()
    {
        _remove(this);
    }
}
