using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Stores a download job and the segments that belong to it.
/// Cookie and session data stay outside this contract.
/// </summary>
public interface IDownloadRepository
{
    /// <summary>
    /// Inserts <paramref name="job"/> and <paramref name="segments"/> in one commit.
    /// </summary>
    void Add(DownloadJob job, IReadOnlyList<Segment> segments);

    /// <summary>
    /// Updates <paramref name="job"/> and replaces its segment rows with <paramref name="segments"/> in one commit.
    /// </summary>
    void Update(DownloadJob job, IReadOnlyList<Segment> segments);

    /// <summary>
    /// Returns the job and its segments, or null when <paramref name="id"/> is missing.
    /// </summary>
    (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id);

    /// <summary>
    /// Returns jobs in <paramref name="state"/>, ordered by id. Segment rows are not loaded.
    /// </summary>
    IReadOnlyList<DownloadJob> ListByState(DownloadState state);

    /// <summary>
    /// Returns every job, ordered by id. Segment rows are not loaded.
    /// </summary>
    IReadOnlyList<DownloadJob> List();

    /// <summary>
    /// Removes the job row and its segment rows.
    /// A missing id leaves the store unchanged.
    /// </summary>
    void Remove(Guid id);
}
