using Idm.Application;
using Idm.Application.Grabber;
using Idm.Domain.Grabber;
using Idm.Domain.Queues;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class GrabberSchedulerTests
{
    [Fact]
    public void RunningProjectDoesNotStart()
    {
        var origin = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        var scheduler = new GrabberScheduler(new AdvanceableTimeProvider(origin), new RecordingCompletion());
        var project = Project(GrabberRunState.Exploring, origin, overwrite: false);

        Assert.True(GrabberScheduler.IsRunning(project.RunState));
        Assert.False(scheduler.TryStart(project, periodicSync: true, out var started));

        Assert.Same(project, started);
        Assert.Equal(GrabberRunState.Exploring, started.RunState);
        Assert.False(started.OverwriteExisting);
    }

    [Fact]
    public void OpenWizardDoesNotStart()
    {
        var origin = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        var scheduler = new GrabberScheduler(new AdvanceableTimeProvider(origin), new RecordingCompletion());
        var project = Project(GrabberRunState.WizardOpen, origin, overwrite: false);

        Assert.False(scheduler.TryStart(project, periodicSync: true, out var started));

        Assert.Same(project, started);
        Assert.Equal(GrabberRunState.WizardOpen, started.RunState);
        Assert.False(started.OverwriteExisting);
    }

    [Fact]
    public void StoppedProjectStartsAtItsScheduledTime()
    {
        var origin = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        var clock = new AdvanceableTimeProvider(origin);
        var scheduler = new GrabberScheduler(clock, new RecordingCompletion());
        var start = origin.AddHours(1);
        var closed = Project(GrabberRunState.Closed, start, overwrite: false);
        var open = Project(GrabberRunState.OpenAndStopped, start, overwrite: true);

        Assert.False(scheduler.TryStart(closed, periodicSync: false, out var earlyClosed));
        Assert.Same(closed, earlyClosed);
        Assert.False(scheduler.TryStart(open, periodicSync: false, out var earlyOpen));
        Assert.Same(open, earlyOpen);

        clock.Advance(TimeSpan.FromHours(1));

        Assert.True(scheduler.TryStart(closed, periodicSync: false, out var startedClosed));
        Assert.Equal(GrabberRunState.Exploring, startedClosed.RunState);
        Assert.False(startedClosed.OverwriteExisting);
        Assert.False(closed.OverwriteExisting);

        Assert.True(scheduler.TryStart(open, periodicSync: false, out var startedOpen));
        Assert.Equal(GrabberRunState.Exploring, startedOpen.RunState);
        Assert.True(startedOpen.OverwriteExisting);
    }

    [Fact]
    public void PeriodicSyncTurnsOnOverwrite()
    {
        var origin = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        var scheduler = new GrabberScheduler(new AdvanceableTimeProvider(origin), new RecordingCompletion());
        var project = Project(GrabberRunState.OpenAndStopped, origin, overwrite: false);

        Assert.True(scheduler.TryStart(project, periodicSync: true, out var started));

        Assert.True(started.OverwriteExisting);
        Assert.False(project.OverwriteExisting);
        Assert.Equal(GrabberRunState.Exploring, started.RunState);
        Assert.Equal(project.Id, started.Id);
        Assert.Equal(project.Name, started.Name);
        Assert.Equal(project.StartPage, started.StartPage);
        Assert.Equal(project.StartAt, started.StartAt);
        Assert.Equal(project.StopAt, started.StopAt);
    }

    [Fact]
    public async Task EndActionRunsOnceAfterTenSeconds()
    {
        var origin = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        var clock = new AdvanceableTimeProvider(origin);
        var completion = new RecordingCompletion();
        var scheduler = new GrabberScheduler(clock, completion);

        var pending = scheduler.ApplyEndActionAsync(QueueCompletion.ExitProgram);

        Assert.False(pending.IsCompleted);
        Assert.Empty(completion.Actions);

        clock.Advance(TimeSpan.FromSeconds(10));
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        var action = Assert.Single(completion.Actions);
        Assert.Equal(QueueCompletion.ExitProgram, action);

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Single(completion.Actions);
    }

    private static GrabberProject Project(GrabberRunState runState, DateTimeOffset startAt, bool overwrite)
        => new(
            Guid.NewGuid(),
            "Site",
            string.Empty,
            "https://example.com/index.html",
            [],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwrite,
            [],
            [],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            startAt: startAt,
            stopAt: startAt.AddHours(2),
            runState: runState);

    private sealed class RecordingCompletion : ICompletionActions
    {
        public List<QueueCompletion> Actions { get; } = [];

        public void Request(QueueCompletion action)
        {
            Actions.Add(action);
        }
    }

    /// <summary>
    /// Clock whose <see cref="Advance"/> completes timers created through <see cref="TimeProvider"/>.
    /// <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> waits on those timers.
    /// </summary>
    private sealed class AdvanceableTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private DateTimeOffset _utcNow;
        private readonly List<ScheduledTimer> _timers = [];

        public AdvanceableTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _utcNow;
            }
        }

        public void Advance(TimeSpan by)
        {
            if (by < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(by), by, "The clock only moves forward.");
            }

            List<Action> due = [];
            lock (_gate)
            {
                _utcNow += by;
                foreach (var timer in _timers)
                {
                    timer.CollectDue(_utcNow, due);
                }
            }

            foreach (var fire in due)
            {
                fire();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            var timer = new ScheduledTimer(this, callback, state, period);
            lock (_gate)
            {
                timer.Arm(dueTime, _utcNow);
                _timers.Add(timer);
            }

            return timer;
        }

        private void Forget(ScheduledTimer timer)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ScheduledTimer : ITimer
        {
            private readonly AdvanceableTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private TimeSpan _period;
            private DateTimeOffset? _due;
            private bool _disposed;

            public ScheduledTimer(
                AdvanceableTimeProvider owner,
                TimerCallback callback,
                object? state,
                TimeSpan period)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
                _period = period;
            }

            public void Arm(TimeSpan dueTime, DateTimeOffset now)
            {
                _due = DueFrom(dueTime, now);
            }

            public void CollectDue(DateTimeOffset now, List<Action> due)
            {
                if (_disposed || _due is not DateTimeOffset when || now < when)
                {
                    return;
                }

                if (_period <= TimeSpan.Zero)
                {
                    _due = null;
                }
                else
                {
                    _due = when + _period;
                }

                var callback = _callback;
                var state = _state;
                due.Add(() => callback(state));
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._gate)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    _period = period;
                    _due = DueFrom(dueTime, _owner._utcNow);
                    return true;
                }
            }

            public void Dispose()
            {
                lock (_owner._gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _due = null;
                }

                _owner.Forget(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            private static DateTimeOffset? DueFrom(TimeSpan dueTime, DateTimeOffset now)
            {
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    return null;
                }

                if (dueTime < TimeSpan.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(dueTime), dueTime, "The due time cannot be negative.");
                }

                return now + dueTime;
            }
        }
    }
}
