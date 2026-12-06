using Idm.Domain.Grabber;
using Idm.Domain.Queues;

namespace Idm.Application.Grabber;

/// <summary>
/// Starts a saved grabber project when its schedule time arrives, and only when the project is stopped.
/// A periodic sync start turns on overwrite of existing files.
/// After the project ends, this waits <see cref="EndActionDelay"/> on <see cref="TimeProvider"/>
/// and then requests the completion action once.
/// <see cref="QueueCompletion.ExitProgram"/> is that request when the schedule asks to leave the program.
/// This type does not call <see cref="Environment.Exit"/>, does not fetch a page, and does not open a socket.
/// </summary>
public sealed class GrabberScheduler
{
    /// <summary>How long to wait after the project ends before the completion action.</summary>
    public static readonly TimeSpan EndActionDelay = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time;
    private readonly ICompletionActions _completion;

    /// <summary>
    /// Stores the clock and the completion port.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> or <paramref name="completion"/> is null.</exception>
    public GrabberScheduler(TimeProvider time, ICompletionActions completion)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(completion);
        _time = time;
        _completion = completion;
    }

    /// <summary>
    /// True when <paramref name="state"/> is a pass in progress.
    /// <see cref="GrabberRunState.Exploring"/> is that running state.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not defined.</exception>
    public static bool IsRunning(GrabberRunState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Run state is not defined.");
        }

        return state == GrabberRunState.Exploring;
    }

    /// <summary>
    /// True when the project is closed, or open on its main action and stopped.
    /// A wizard-open or running project is not stopped.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not defined.</exception>
    public static bool IsStopped(GrabberRunState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Run state is not defined.");
        }

        return state is GrabberRunState.Closed or GrabberRunState.OpenAndStopped;
    }

    /// <summary>
    /// Starts <paramref name="project"/> when <see cref="GrabberProject.StartAt"/> has arrived
    /// and <see cref="IsStopped"/> is true.
    /// A wizard-open project and a running (<see cref="GrabberRunState.Exploring"/>) project stay as they are.
    /// The start window ends at <see cref="GrabberProject.StopAt"/> when a stop is stored.
    /// <paramref name="periodicSync"/> turns <see cref="GrabberProject.OverwriteExisting"/> on for the started copy.
    /// Nothing is fetched.
    /// </summary>
    /// <param name="started">
    /// The project to run when this returns true. The same instance when this returns false.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public bool TryStart(GrabberProject project, bool periodicSync, out GrabberProject started)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!IsStopped(project.RunState) || !IsInsideStartWindow(project))
        {
            started = project;
            return false;
        }

        started = Copy(
            project,
            overwriteExisting: periodicSync || project.OverwriteExisting,
            GrabberRunState.Exploring);
        return true;
    }

    /// <summary>
    /// Waits <see cref="EndActionDelay"/> on the scheduler clock, then requests <paramref name="action"/> once.
    /// Pass <see cref="QueueCompletion.ExitProgram"/> when the schedule asks to leave the program.
    /// That call is the exit request. This method does not call <see cref="Environment.Exit"/>.
    /// A cancelled <paramref name="cancellationToken"/> skips the request.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="action"/> is not defined.</exception>
    public async Task ApplyEndActionAsync(QueueCompletion action, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "Completion action is not defined.");
        }

        await Task.Delay(EndActionDelay, _time, cancellationToken).ConfigureAwait(false);
        _completion.Request(action);
    }

    private bool IsInsideStartWindow(GrabberProject project)
    {
        if (project.StartAt is not DateTimeOffset start)
        {
            return false;
        }

        var now = _time.GetUtcNow();
        if (now < start)
        {
            return false;
        }

        return project.StopAt is not DateTimeOffset stop || now < stop;
    }

    private static GrabberProject Copy(GrabberProject project, bool overwriteExisting, GrabberRunState runState)
    {
        return new GrabberProject(
            project.Id,
            project.Name,
            project.Description,
            project.StartPage,
            project.ExitPages,
            project.SaveMode,
            project.ConvertLinks,
            overwriteExisting,
            project.PageFilters,
            project.FileFilters,
            project.CurrentSiteDepth,
            project.OtherSitesDepth,
            project.Login,
            project.Template,
            project.StartAt,
            project.StopAt,
            runState,
            project.MinimumFileBytes,
            project.MaximumFileBytes,
            project.ExploreJavaScript);
    }
}
