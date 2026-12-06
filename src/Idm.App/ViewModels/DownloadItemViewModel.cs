using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Idm.App.Resources;
using Idm.App.Shell;
using Idm.Domain.Downloads;
using Idm.Domain.Queues;

namespace Idm.App.ViewModels;

/// <summary>How a file name is drawn in the grid. The glyph follows the extension.</summary>
public enum FileKind
{
    /// <summary>An extension the category glyphs do not recognize.</summary>
    Other,

    /// <summary>A compressed archive.</summary>
    Compressed,

    /// <summary>A document.</summary>
    Document,

    /// <summary>Audio.</summary>
    Music,

    /// <summary>A program.</summary>
    Program,

    /// <summary>Video.</summary>
    Video,
}

/// <summary>Which status treatment a row uses.</summary>
public enum RowStatusKind
{
    /// <summary>State text with no progress bar and no badge.</summary>
    Plain,

    /// <summary>Sky label and a sky bar.</summary>
    Downloading,

    /// <summary>Amber label and an amber bar.</summary>
    Paused,

    /// <summary>Completed badge using the action color.</summary>
    Completed,

    /// <summary>Indigo badge for a queued job whose queue has a start time.</summary>
    Scheduled,
}

/// <summary>
/// One stored job shown in the main list.
/// Progress changes its byte counts. It does not open a connection.
/// </summary>
public sealed class DownloadItemViewModel : ObservableObject
{
    private readonly string? _queueName;
    private readonly DateTimeOffset? _queueStart;
    private DownloadState _state;
    private long _receivedBytes;
    private long _totalBytes;
    private bool _isChecked;
    private double? _bytesPerSecond;

    /// <summary>
    /// Copies the fields the list shows from <paramref name="job"/>.
    /// <paramref name="queue"/> supplies the name and the icon when its id is the job's queue.
    /// The icon is not read from storage.
    /// </summary>
    public DownloadItemViewModel(DownloadJob job, DownloadQueue? queue = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        Id = job.Id;
        Url = job.Url;
        _state = job.State;
        QueueId = job.QueueId;
        CategoryId = job.CategoryId;
        var matched = queue is not null && queue.Id == job.QueueId;
        QueueIcon = matched ? QueueIcon.From(queue!) : QueueIcon.None;
        _queueName = matched ? queue!.Name : null;
        _queueStart = matched ? queue!.StartAt : null;
        _receivedBytes = job.ReceivedBytes;
        _totalBytes = job.TotalBytes;
        FileName = DisplayName(job.FinalPath);
        var extension = ExtensionOf(FileName);
        FileIcon = CategoryGlyph.ForExtensions(extension.Length == 0 ? [] : [extension]);
        FileKind = KindOf(FileIcon);
    }

    /// <summary>Identity of the stored job.</summary>
    public Guid Id { get; }

    /// <summary>Download address.</summary>
    public string Url { get; }

    /// <summary>File name taken from the final path. A missing name is a dash.</summary>
    public string FileName { get; }

    /// <summary>Glyph for <see cref="FileKind"/>.</summary>
    public string FileIcon { get; }

    /// <summary>Type of <see cref="FileName"/>, used to color the glyph.</summary>
    public FileKind FileKind { get; }

    /// <summary>True when the row checkbox is on. Start, stop, and delete use checked rows.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }

    /// <summary>State loaded from storage. Start and stop replace it.</summary>
    public DownloadState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                NotifyStatus();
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

    /// <summary>Visual treatment of <see cref="State"/>.</summary>
    public RowStatusKind StatusKind => State switch
    {
        DownloadState.Downloading => RowStatusKind.Downloading,
        DownloadState.Paused => RowStatusKind.Paused,
        DownloadState.Completed => RowStatusKind.Completed,
        DownloadState.Queued when _queueStart is not null => RowStatusKind.Scheduled,
        _ => RowStatusKind.Plain,
    };

    /// <summary>Scheduled badge text. A queue without a start time is a dash.</summary>
    public string ScheduledText => _queueStart is DateTimeOffset start
        ? string.Format(CultureInfo.InvariantCulture, UiText.Get("Grid.Scheduled"), QueueScheduleText.Clock(start))
        : Dash;

    /// <summary>Queue that owns this job, when it is still queued.</summary>
    public Guid? QueueId { get; }

    /// <summary>Category this job belongs to, when one was chosen.</summary>
    public Guid? CategoryId { get; }

    /// <summary>Glyph derived from the queue's kind, mode, and start time.</summary>
    public QueueIcon QueueIcon { get; }

    /// <summary>Text shown in the queue column. Empty when the job has no queue.</summary>
    public string QueueIconDescription => QueueIcon.Description;

    /// <summary>True when the job belongs to a loaded queue.</summary>
    public bool HasQueue => _queueName is not null;

    /// <summary>True when that queue has a start time.</summary>
    public bool QueueIsScheduled => _queueStart is not null;

    /// <summary>Queue name, plus its clock when the queue is scheduled. A missing queue is a dash.</summary>
    public string QueueText
    {
        get
        {
            if (_queueName is null)
            {
                return Dash;
            }

            return _queueStart is DateTimeOffset start
                ? string.Create(CultureInfo.InvariantCulture, $"{_queueName} {QueueScheduleText.Clock(start)}")
                : _queueName;
        }
    }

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

    /// <summary>Whole-file size. Zero means the size is not known yet, so the cell is a dash.</summary>
    public string SizeText => TotalBytes > 0 ? ByteText.Format(TotalBytes) : Dash;

    /// <summary>Received divided by the whole file, from 0 to 1. Unknown size is 0.</summary>
    public double ProgressRatio
    {
        get
        {
            if (TotalBytes <= 0)
            {
                return 0;
            }

            var ratio = (double)ReceivedBytes / TotalBytes;
            if (!double.IsFinite(ratio) || ratio < 0)
            {
                return 0;
            }

            return ratio > 1 ? 1 : ratio;
        }
    }

    /// <summary>Whole percent of <see cref="ProgressRatio"/>. Unknown size is a dash.</summary>
    public string ProgressPercent => TotalBytes > 0
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)Math.Round(ProgressRatio * 100d, MidpointRounding.AwayFromZero)}%")
        : Dash;

    /// <summary>True when a measured download speed is on screen.</summary>
    public bool HasLiveSpeed => State == DownloadState.Downloading && _bytesPerSecond is > 0;

    /// <summary>Measured speed while the job is downloading. Otherwise a dash.</summary>
    public string SpeedText => HasLiveSpeed ? SessionSpeed.Format(_bytesPerSecond!.Value) : Dash;

    /// <summary>Time left from the measured speed and the bytes still missing. Otherwise a dash.</summary>
    public string RemainingText
    {
        get
        {
            if (!HasLiveSpeed || TotalBytes <= ReceivedBytes)
            {
                return Dash;
            }

            var seconds = (TotalBytes - ReceivedBytes) / _bytesPerSecond!.Value;
            if (!double.IsFinite(seconds) || seconds < 0)
            {
                return Dash;
            }

            var value = TimeSpan.FromSeconds(seconds);
            if (value.TotalHours >= 1)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"{(long)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}");
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{(int)value.TotalMinutes:00}:{value.Seconds:00}");
        }
    }

    /// <summary>Last attempt time. The job does not store one, so the cell is a dash.</summary>
    public string LastAttemptText => Dash;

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

        NotifyProgress();
    }

    /// <summary>
    /// Stores a speed already measured from received bytes.
    /// Null, or a speed that is not positive, leaves the speed cell as a dash.
    /// This does not open a connection.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bytesPerSecond"/> is negative or not finite.
    /// </exception>
    internal void ApplyMeasuredSpeed(double? bytesPerSecond)
    {
        if (bytesPerSecond is double rate && (!double.IsFinite(rate) || rate < 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(bytesPerSecond),
                bytesPerSecond,
                "Speed must be a finite value that is zero or greater.");
        }

        _bytesPerSecond = bytesPerSecond;
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(HasLiveSpeed));
    }

    private static string Dash => UiText.Get("Shell.SpeedUnknown");

    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(ScheduledText));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(HasLiveSpeed));
    }

    private void NotifyProgress()
    {
        OnPropertyChanged(nameof(ProgressRatio));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(RemainingText));
    }

    private static string DisplayName(string finalPath)
    {
        var name = Path.GetFileName(finalPath);
        return string.IsNullOrWhiteSpace(name) ? Dash : name;
    }

    private static string ExtensionOf(string fileName)
    {
        if (fileName == Dash)
        {
            return "";
        }

        return Path.GetExtension(fileName).TrimStart('.');
    }

    private static FileKind KindOf(string glyph)
    {
        if (glyph == CategoryGlyph.Package)
        {
            return FileKind.Compressed;
        }

        if (glyph == CategoryGlyph.Document)
        {
            return FileKind.Document;
        }

        if (glyph == CategoryGlyph.Music)
        {
            return FileKind.Music;
        }

        if (glyph == CategoryGlyph.Program)
        {
            return FileKind.Program;
        }

        if (glyph == CategoryGlyph.Video)
        {
            return FileKind.Video;
        }

        return FileKind.Other;
    }
}
