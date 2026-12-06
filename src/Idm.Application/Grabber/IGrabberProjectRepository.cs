using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// Stores grabber projects in the application database.
/// Saving, scheduling, and deleting a project do not start a crawl and do not remove download jobs.
/// Result addresses are stored text. This contract does not fetch them.
/// </summary>
public interface IGrabberProjectRepository
{
    /// <summary>
    /// Inserts <paramref name="project"/> or replaces its setup fields when the id already exists.
    /// Stored result addresses are left in place on replace.
    /// A name that matches another project is rejected. The comparison ignores case and surrounding spaces.
    /// </summary>
    void Save(GrabberProject project);

    /// <summary>Returns the project, or null when <paramref name="id"/> is missing.</summary>
    GrabberProject? Get(Guid id);

    /// <summary>Returns every project, ordered by name, then id.</summary>
    IReadOnlyList<GrabberProject> List();

    /// <summary>
    /// Removes the project row.
    /// A missing id leaves the store unchanged.
    /// Download jobs, including jobs that already belong to a category, stay in the main list.
    /// </summary>
    void Delete(Guid id);

    /// <summary>
    /// Records the schedule start and stop on the project.
    /// Run state is not changed. A crawl is not started.
    /// </summary>
    /// <exception cref="InvalidOperationException">The project does not exist.</exception>
    void Schedule(Guid id, DateTimeOffset? startAt, DateTimeOffset? stopAt);

    /// <summary>
    /// Replaces the stored result addresses for the project.
    /// An empty list clears them. Nothing is fetched, and download jobs are not changed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The project does not exist.</exception>
    void ReplaceResults(Guid id, IReadOnlyList<string> urls);

    /// <summary>Returns the stored result addresses in stored order.</summary>
    /// <exception cref="InvalidOperationException">The project does not exist.</exception>
    IReadOnlyList<string> ListResults(Guid id);
}
