using Idm.Domain.Downloads;

namespace Idm.App.ViewModels;

/// <summary>The fields a sidebar count or filter reads from one loaded job.</summary>
public readonly record struct SidebarJob(Guid? CategoryId, Guid? QueueId, DownloadState State);

/// <summary>
/// Which loaded jobs a sidebar node shows, and which of them belong to that node.
/// Counts use <see cref="Belongs"/>. The list filter uses <see cref="Visible"/>.
/// A grabber row keeps the current rule: selecting it shows every job, and no download job belongs to it.
/// </summary>
public static class SidebarMembership
{
    /// <summary>True when <paramref name="job"/> stays in the list while this node is selected.</summary>
    public static bool Visible(TreeNodeKind kind, Guid? nodeId, SidebarJob job)
    {
        return kind switch
        {
            TreeNodeKind.Category => MatchesCategory(nodeId, job),
            TreeNodeKind.Queue => MatchesQueue(nodeId, job),
            TreeNodeKind.Unfinished => job.State != DownloadState.Completed,
            TreeNodeKind.Finished => job.State == DownloadState.Completed,
            TreeNodeKind.All => true,
            TreeNodeKind.GrabberProjects => true,
            TreeNodeKind.GrabberProject => true,
            _ => true,
        };
    }

    /// <summary>True when <paramref name="job"/> is one of the jobs counted on this node.</summary>
    public static bool Belongs(TreeNodeKind kind, Guid? nodeId, SidebarJob job)
    {
        return kind switch
        {
            TreeNodeKind.Category => MatchesCategory(nodeId, job),
            TreeNodeKind.Queue => MatchesQueue(nodeId, job),
            TreeNodeKind.Unfinished => job.State != DownloadState.Completed,
            TreeNodeKind.Finished => job.State == DownloadState.Completed,
            TreeNodeKind.All => true,
            _ => false,
        };
    }

    /// <summary>How many jobs in <paramref name="jobs"/> belong to this node.</summary>
    public static int Count(TreeNodeKind kind, Guid? nodeId, IReadOnlyList<SidebarJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var count = 0;
        foreach (var job in jobs)
        {
            if (Belongs(kind, nodeId, job))
            {
                count++;
            }
        }

        return count;
    }

    private static bool MatchesCategory(Guid? nodeId, SidebarJob job)
        => nodeId is Guid categoryId && job.CategoryId == categoryId;

    private static bool MatchesQueue(Guid? nodeId, SidebarJob job)
        => nodeId is Guid queueId && job.QueueId == queueId;
}
