using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// A job loaded from storage that should be resumed, the Resume trigger, and the segments that still need work.
/// This value does not open a connection or a file, and it does not change the job.
/// </summary>
public sealed class ResumePlan
{
    /// <summary>
    /// Names <paramref name="job"/>, <paramref name="trigger"/>, and the segments still worth resuming.
    /// </summary>
    public ResumePlan(
        DownloadJob job,
        DownloadTrigger trigger,
        IReadOnlyList<Segment> candidateSegments)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(candidateSegments);

        Job = job;
        Trigger = trigger;
        CandidateSegments = candidateSegments;
    }

    /// <summary>Job the plan refers to. The planner does not change it.</summary>
    public DownloadJob Job { get; }

    /// <summary>Trigger the plan names. This is <see cref="DownloadTrigger.Resume"/> for every plan.</summary>
    public DownloadTrigger Trigger { get; }

    /// <summary>Segments that still have work. Complete spans are left out. The list may be empty.</summary>
    public IReadOnlyList<Segment> CandidateSegments { get; }
}

/// <summary>
/// Builds a resume plan from a job and the segments loaded with it.
/// The planner keeps no memory of a previous run. It does not open HTTP, a socket, or a file,
/// and it does not call <see cref="DownloadStateMachine.Transition"/>.
/// Downloading and Resolving are named with <see cref="DownloadTrigger.Resume"/> even though
/// that pair is not a legal transition. The plan only names the trigger.
/// </summary>
public static class ResumePlanner
{
    /// <summary>
    /// Returns a plan when <paramref name="job"/> is Downloading, Paused, or Resolving.
    /// Completed, Created, Queued, Failed, Assembling, and Scanning return null.
    /// A resumable job whose segments are all finished is still returned, with an empty candidate list.
    /// </summary>
    public static ResumePlan? Plan(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        if (!IsResumeState(job.State))
        {
            return null;
        }

        var candidates = new List<Segment>(segments.Count);
        foreach (var segment in segments)
        {
            ArgumentNullException.ThrowIfNull(segment);
            if (IsCandidate(segment))
            {
                candidates.Add(segment);
            }
        }

        return new ResumePlan(job, DownloadTrigger.Resume, candidates);
    }

    /// <summary>
    /// Returns a plan for each resumable job, in the same order. Jobs that are not resumable,
    /// including Completed, are left out and are not modified.
    /// </summary>
    public static IReadOnlyList<ResumePlan> PlanAll(
        IEnumerable<(DownloadJob Job, IReadOnlyList<Segment> Segments)> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);

        var plans = new List<ResumePlan>();
        foreach (var (job, segments) in jobs)
        {
            var plan = Plan(job, segments);
            if (plan is not null)
            {
                plans.Add(plan);
            }
        }

        return plans;
    }

    private static bool IsResumeState(DownloadState state)
    {
        return state is DownloadState.Downloading or DownloadState.Paused or DownloadState.Resolving;
    }

    private static bool IsCandidate(Segment segment)
    {
        return HasRemainingBytes(segment) || segment.State != SegmentState.Complete;
    }

    /// <summary>
    /// Inclusive span length is <c>End - Start + 1</c>. Bytes remain while
    /// <c>Received</c> has not reached that length, which is <c>Received &lt;= End - Start</c>.
    /// </summary>
    private static bool HasRemainingBytes(Segment segment)
    {
        return segment.Received <= segment.End - segment.Start;
    }
}
