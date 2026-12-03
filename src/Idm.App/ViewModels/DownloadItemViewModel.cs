using CommunityToolkit.Mvvm.ComponentModel;
using Idm.App.Resources;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;

namespace Idm.App.ViewModels;

/// <summary>
/// One stored job shown in the main list.
/// Progress changes its byte counts. It does not open a connection.
/// </summary>
public sealed class DownloadItemViewModel : ObservableObject
{
    private DownloadState _state;
    private long _receivedBytes;
    private long _totalBytes;

    /// <summary>
    /// Copies the fields the list shows from <paramref name="job"/>.
    /// <paramref name="queue"/> supplies the icon when its id is the job's queue. The icon is not read from storage.
    /// </summary>
    public DownloadItemViewModel(DownloadJob job, DownloadQueue? queue = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        Id = job.Id;
        Url = job.Url;
        _state = job.State;
        QueueId = job.QueueId;
        CategoryId = job.CategoryId;
        QueueIcon = queue is not null && queue.Id == job.QueueId
            ? QueueIcon.From(queue)
            : QueueIcon.None;
        _receivedBytes = job.ReceivedBytes;
        _totalBytes = job.TotalBytes;
    }

    /// <summary>Identity of the stored job.</summary>
    public Guid Id { get; }

    /// <summary>Download address.</summary>
    public string Url { get; }

    /// <summary>State loaded from storage. Start and stop replace it.</summary>
    public DownloadState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    /// <summary>Localized name of <see cref="State"/>.</summary>
    public string StateText
    {
        get
        {
            var name = Enum.GetName(State);
            return UiText.Get(name is null ? "" : "State." + name);
        }
    }

    /// <summary>Queue that owns this job, when it is still queued.</summary>
    public Guid? QueueId { get; }

    /// <summary>Category this job belongs to, when one was chosen.</summary>
    public Guid? CategoryId { get; }

    /// <summary>Glyph derived from the queue's kind, mode, and start time.</summary>
    public QueueIcon QueueIcon { get; }

    /// <summary>Text shown in the queue column. Empty when the job has no queue.</summary>
    public string QueueIconDescription => QueueIcon.Description;

    /// <summary>Bytes received so far.</summary>
    public long ReceivedBytes
    {
        get => _receivedBytes;
        private set => SetProperty(ref _receivedBytes, value);
    }

    /// <summary>Size reported for the whole file.</summary>
    public long TotalBytes
    {
        get => _totalBytes;
        private set => SetProperty(ref _totalBytes, value);
    }

    /// <summary>Shows <paramref name="state"/> after a command changes the stored job.</summary>
    internal void ApplyState(DownloadState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "State is not a defined download state.");
        }

        State = state;
    }

    /// <summary>
    /// Applies one progress report. A null total leaves <see cref="TotalBytes"/> unchanged.
    /// </summary>
    internal void Apply(long receivedBytes, long? totalBytes)
    {
        ReceivedBytes = receivedBytes;
        if (totalBytes is long total)
        {
            TotalBytes = total;
        }
    }
}
