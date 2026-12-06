using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Idm.App.Resources;
using Idm.App.Shell;
using Idm.Domain.Downloads;

namespace Idm.App.ViewModels;

/// <summary>Which panel the details window is showing.</summary>
public enum DetailsTab
{
    /// <summary>Address, measures, progress, and the segment table.</summary>
    Status,

    /// <summary>Per-file speed limit. The controls stay disabled.</summary>
    Limiter,

    /// <summary>Per-file completion options. The controls stay disabled.</summary>
    Completion,
}

/// <summary>
/// One stored segment, shown as a row.
/// The bar width is this segment's received bytes over its inclusive length.
/// </summary>
public sealed class DownloadSegmentRow
{
    /// <summary>Copies the fields the table shows from <paramref name="segment"/>.</summary>
    public DownloadSegmentRow(int number, Segment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (number < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "Segment numbers start at 1.");
        }

        DownloadId = segment.DownloadId;
        Number = number.ToString("00", CultureInfo.InvariantCulture);
        ReceivedText = segment.Received < 0 ? Dash : ByteText.Format(segment.Received);
        ProgressRatio = RatioOf(segment);
        StateText = Label(segment.State);
        IsActive = segment.State == SegmentState.Active;
    }

    /// <summary>Job this row belongs to.</summary>
    public Guid DownloadId { get; }

    /// <summary>1-based position in the table, two digits.</summary>
    public string Number { get; }

    /// <summary>Bytes received in this span.</summary>
    public string ReceivedText { get; }

    /// <summary>Received divided by the inclusive length, from 0 to 1.</summary>
    public double ProgressRatio { get; }

    /// <summary>Localized <see cref="SegmentState"/>.</summary>
    public string StateText { get; }

    /// <summary>True when this span is transferring.</summary>
    public bool IsActive { get; }

    /// <summary>
    /// Inclusive length is <c>End - Start + 1</c>.
    /// A length of zero, or a received count that is not finite, is 0.
    /// A received count past the end is 1.
    /// </summary>
    public static double RatioOf(Segment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var length = segment.End - segment.Start + 1;
        if (length <= 0)
        {
            return 0;
        }

        var ratio = (double)segment.Received / length;
        if (!double.IsFinite(ratio) || ratio < 0)
        {
            return 0;
        }

        return ratio > 1 ? 1 : ratio;
    }

    private static string Dash => UiText.Get("Shell.SpeedUnknown");

    private static string Label(SegmentState state)
    {
        var key = state switch
        {
            SegmentState.Pending => "Details.SegmentPending",
            SegmentState.Active => "Details.SegmentActive",
            SegmentState.Complete => "Details.SegmentComplete",
            SegmentState.Failed => "Details.SegmentFailed",
            _ => "",
        };
        return UiText.Get(key);
    }
}

/// <summary>
/// Details of the row that was opened.
/// Segments are the ones stored for that job. Another job's segments are left out.
/// The resume badge is shown only when that record contains at least one segment.
/// Speed-limit and completion controls are not on this model, so they cannot be saved.
/// This type does not open a connection.
/// </summary>
public sealed class DownloadDetailsViewModel : ObservableObject
{
    private readonly DownloadItemViewModel _item;
    private readonly DownloadJob _job;
    private readonly IReadOnlyList<DownloadSegmentRow> _rows;
    private readonly Action _pause;
    private DetailsTab _selectedTab = DetailsTab.Status;

    /// <summary>
    /// Binds <paramref name="item"/> to the stored <paramref name="job"/> and its <paramref name="segments"/>.
    /// <paramref name="pause"/> is the current stop for this job only.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="item"/> and <paramref name="job"/> are different downloads.
    /// </exception>
    public DownloadDetailsViewModel(
        DownloadItemViewModel item,
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        Action pause)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(pause);
        if (item.Id != job.Id)
        {
            throw new ArgumentException("The row is a different download.", nameof(item));
        }

        _item = item;
        _job = job;
        _pause = pause;
        _rows = RowsFor(job.Id, segments);
        _item.PropertyChanged += OnItemChanged;
        ShowStatusCommand = new RelayCommand(() => SelectedTab = DetailsTab.Status);
        ShowLimiterCommand = new RelayCommand(() => SelectedTab = DetailsTab.Limiter);
        ShowCompletionCommand = new RelayCommand(() => SelectedTab = DetailsTab.Completion);
        PauseCommand = new RelayCommand(Pause);
    }

    /// <summary>Identity of the opened download.</summary>
    public Guid JobId => _job.Id;

    /// <summary>File name of the opened row.</summary>
    public string FileName => _item.FileName;

    /// <summary>Address stored on the opened job.</summary>
    public string Url => _job.Url;

    /// <summary>Finished-file path stored on the opened job.</summary>
    public string SavePath => _job.FinalPath;

    /// <summary>State, and the percent when the size is known.</summary>
    public string Headline
    {
        get
        {
            var percent = _item.ProgressPercent;
            if (percent == Dash)
            {
                return _item.StateText;
            }

            return string.Create(CultureInfo.InvariantCulture, $"{_item.StateText} {percent}");
        }
    }

    /// <summary>Received over the whole file. An unknown size is a dash.</summary>
    public string DownloadedText => _item.TotalBytes > 0
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{ByteText.Format(_item.ReceivedBytes)} / {ByteText.Format(_item.TotalBytes)}")
        : Dash;

    /// <summary>Measured speed of this job. Otherwise a dash.</summary>
    public string SpeedText => _item.SpeedText;

    /// <summary>Time left for this job. Otherwise a dash.</summary>
    public string RemainingText => _item.RemainingText;

    /// <summary>
    /// Active segments stored for this job.
    /// No stored segments means the count is absent, so the card is a dash.
    /// </summary>
    public string ConnectionText
    {
        get
        {
            if (_rows.Count == 0)
            {
                return Dash;
            }

            var active = 0;
            foreach (var row in _rows)
            {
                if (row.IsActive)
                {
                    active++;
                }
            }

            return active.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Received divided by the whole file, from 0 to 1.</summary>
    public double ProgressRatio => _item.ProgressRatio;

    /// <summary>Whole percent of <see cref="ProgressRatio"/>. Unknown size is a dash.</summary>
    public string ProgressPercent => _item.ProgressPercent;

    /// <summary>How many segments were stored for this job.</summary>
    public string KnownSegmentsText => string.Format(
        CultureInfo.InvariantCulture,
        UiText.Get("Details.KnownSegments"),
        _rows.Count);

    /// <summary>Title of the segment table, including that count.</summary>
    public string SegmentTableText => string.Format(
        CultureInfo.InvariantCulture,
        UiText.Get("Details.SegmentTable"),
        _rows.Count);

    /// <summary>
    /// True when the stored record contains a segment for this job.
    /// Those rows are the ranges the record kept. An empty record hides the badge.
    /// </summary>
    public bool ResumeSupported => _rows.Count > 0;

    /// <summary>Segments stored for this job, in start order.</summary>
    public IReadOnlyList<DownloadSegmentRow> Segments => _rows;

    /// <summary>The panel on screen. Switching panels does not write settings.</summary>
    public DetailsTab SelectedTab
    {
        get => _selectedTab;
        private set => SetProperty(ref _selectedTab, value);
    }

    /// <summary>Shows the status panel.</summary>
    public IRelayCommand ShowStatusCommand { get; }

    /// <summary>Shows the speed-limit panel. Its controls are disabled in the window.</summary>
    public IRelayCommand ShowLimiterCommand { get; }

    /// <summary>Shows the completion panel. Its controls are disabled in the window.</summary>
    public IRelayCommand ShowCompletionCommand { get; }

    /// <summary>Pauses this job. It does not close the window and does not delete the row.</summary>
    public IRelayCommand PauseCommand { get; }

    /// <summary>Stops listening to the row. Call this when the window closes.</summary>
    public void Release()
    {
        _item.PropertyChanged -= OnItemChanged;
    }

    /// <summary>Calls the stop action for this job.</summary>
    public void Pause()
    {
        _pause();
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(DownloadedText));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(ProgressRatio));
        OnPropertyChanged(nameof(ProgressPercent));
    }

    private static string Dash => UiText.Get("Shell.SpeedUnknown");

    private static List<DownloadSegmentRow> RowsFor(Guid jobId, IReadOnlyList<Segment> segments)
    {
        var owned = new List<Segment>();
        foreach (var segment in segments)
        {
            ArgumentNullException.ThrowIfNull(segment);
            if (segment.DownloadId == jobId)
            {
                owned.Add(segment);
            }
        }

        owned.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        var rows = new List<DownloadSegmentRow>(owned.Count);
        for (var index = 0; index < owned.Count; index++)
        {
            rows.Add(new DownloadSegmentRow(index + 1, owned[index]));
        }

        return rows;
    }
}
