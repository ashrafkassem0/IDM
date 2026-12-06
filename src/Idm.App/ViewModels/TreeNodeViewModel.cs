using System.Collections.ObjectModel;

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
}

/// <summary>
/// One row in the category tree.
/// The grabber folder contains one child for each saved project.
/// Categories, queues, and grabber projects are leaves.
/// </summary>
public class TreeNodeViewModel
{
    /// <summary>
    /// Stores a tree row. <paramref name="allowChildren"/> is set for the empty grabber node.
    /// </summary>
    public TreeNodeViewModel(string title, TreeNodeKind kind, Guid? id, bool allowChildren = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tree node kind is not defined.");
        }

        Title = title;
        Kind = kind;
        Id = id;
        Children = allowChildren ? new ObservableCollection<TreeNodeViewModel>() : null;
    }

    /// <summary>Text shown for this row.</summary>
    public string Title { get; }

    /// <summary>How selection filters the job list.</summary>
    public TreeNodeKind Kind { get; }

    /// <summary>Category, queue, or grabber project id. Empty for the grabber folder.</summary>
    public Guid? Id { get; }

    /// <summary>
    /// Child rows. Null for a category or queue.
    /// An empty collection is the grabber node before any project is loaded.
    /// </summary>
    public ObservableCollection<TreeNodeViewModel>? Children { get; }
}
