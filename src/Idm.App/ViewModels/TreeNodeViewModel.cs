using System.Collections.ObjectModel;

namespace Idm.App.ViewModels;

/// <summary>What a row in the category tree selects.</summary>
public enum TreeNodeKind
{
    /// <summary>One category. Selecting it filters the list by category id.</summary>
    Category,

    /// <summary>One queue. Selecting it filters the list by queue id.</summary>
    Queue,

    /// <summary>Grabber projects. No projects are loaded yet.</summary>
    GrabberProjects,
}

/// <summary>
/// One row in the category tree.
/// A grabber node may contain children later. Categories and queues are leaves.
/// </summary>
public sealed class TreeNodeViewModel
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

    /// <summary>Category or queue id. Empty for the grabber node.</summary>
    public Guid? Id { get; }

    /// <summary>
    /// Child rows. Null for a category or queue.
    /// An empty collection is the grabber node before any project is loaded.
    /// </summary>
    public ObservableCollection<TreeNodeViewModel>? Children { get; }
}
