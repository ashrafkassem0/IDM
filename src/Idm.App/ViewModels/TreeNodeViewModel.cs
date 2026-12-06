using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Idm.App.ViewModels;

/// <summary>What a row in the category tree selects.</summary>
public enum TreeNodeKind
{
    /// <summary>One category. Selecting it filters the list by category id.</summary>
    Category,

    /// <summary>One queue. Selecting it filters the list by queue id.</summary>
    Queue,

    /// <summary>The grabber folder. Its children are saved projects.</summary>
    GrabberProjects,

    /// <summary>One saved grabber project.</summary>
    GrabberProject,

    /// <summary>Every loaded download. Its children are the categories.</summary>
    All,

    /// <summary>Downloads that are not completed.</summary>
    Unfinished,

    /// <summary>Downloads whose state is completed.</summary>
    Finished,
}

/// <summary>
/// One row in the category sidebar.
/// The all-downloads row contains one child for each category.
/// The grabber folder contains one child for each saved project.
/// Categories, queues, status rows, and grabber projects are leaves.
/// </summary>
public class TreeNodeViewModel : ObservableObject
{
    private int _count;
    private string _statusText = "";
    private bool _isSelected;

    /// <summary>
    /// Stores a sidebar row.
    /// <paramref name="allowChildren"/> is set for the all-downloads row and the grabber folder.
    /// <paramref name="scheduleStart"/> is the queue start, when this row is a queue that has one.
    /// </summary>
    public TreeNodeViewModel(
        string title,
        TreeNodeKind kind,
        Guid? id,
        bool allowChildren = false,
        string? icon = null,
        DateTimeOffset? scheduleStart = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tree node kind is not defined.");
        }

        Title = title;
        Kind = kind;
        Id = id;
        Icon = string.IsNullOrEmpty(icon) ? CategoryGlyph.Folder : icon;
        ScheduleStart = scheduleStart;
        Children = allowChildren ? new ObservableCollection<TreeNodeViewModel>() : null;
        if (Children is not null)
        {
            Children.CollectionChanged += OnChildrenChanged;
        }
    }

    /// <summary>Text shown for this row.</summary>
    public string Title { get; }

    /// <summary>How selection filters the job list.</summary>
    public TreeNodeKind Kind { get; }

    /// <summary>Category, queue, or grabber project id. Empty for the all-downloads row, a status row, and the grabber folder.</summary>
    public Guid? Id { get; }

    /// <summary>Segoe MDL2 glyph for this row.</summary>
    public string Icon { get; }

    /// <summary>Queue start. Empty when this row is not a scheduled queue.</summary>
    public DateTimeOffset? ScheduleStart { get; }

    /// <summary>True for a queue that has no start time. The card shows the sky dot.</summary>
    public bool ShowSkyDot => Kind == TreeNodeKind.Queue && ScheduleStart is null;

    /// <summary>True for a queue that has a start time. The card shows the clock.</summary>
    public bool ShowClock => Kind == TreeNodeKind.Queue && ScheduleStart is not null;

    /// <summary>
    /// Child rows. Null for a category, a queue, or a status row.
    /// An empty collection is the grabber folder or the all-downloads row before children are added.
    /// </summary>
    public ObservableCollection<TreeNodeViewModel>? Children { get; }

    /// <summary>True when <see cref="Children"/> contains a row.</summary>
    public bool HasChildren => Children is { Count: > 0 };

    /// <summary>Loaded jobs that belong to this row. A grabber row owns none.</summary>
    public int Count
    {
        get => _count;
        private set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(CountText));
            }
        }
    }

    /// <summary>Western digits for <see cref="Count"/>.</summary>
    public string CountText => Count.ToString(CultureInfo.InvariantCulture);

    /// <summary>Queue status line. Empty for a row that is not a queue.</summary>
    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetProperty(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    /// <summary>True when <see cref="StatusText"/> has a queue line to show.</summary>
    public bool HasStatus => _statusText.Length > 0;

    /// <summary>True when this row is the sidebar selection.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// Sets <see cref="Count"/> from the jobs that belong to this row.
    /// A queue also gets its status line from its start time and that count.
    /// </summary>
    public void ApplyJobs(IReadOnlyList<SidebarJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var count = SidebarMembership.Count(Kind, Id, jobs);
        Count = count;
        StatusText = Kind == TreeNodeKind.Queue
            ? QueueScheduleText.Describe(ScheduleStart, count)
            : "";
    }

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasChildren));
    }
}
