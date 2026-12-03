using Idm.Domain.Downloads;

namespace Idm.Engine.Quota;

/// <summary>
/// Why a download stopped while bytes were still waiting.
/// </summary>
public enum QuotaPauseReason
{
    /// <summary>The shared allowance for this window is used up.</summary>
    Quota,
}

/// <summary>
/// Bytes <see cref="QuotaGovernor.TryConsume"/> allowed, and the next window when the allowance hit zero.
/// This value does not read a socket or a file.
/// </summary>
public readonly record struct QuotaConsumption
{
    /// <summary>
    /// Stores one deduction.
    /// </summary>
    /// <param name="granted">Bytes deducted. Never more than the caller requested. Zero when the window is already closed.</param>
    /// <param name="remaining">Bytes left in the current window after this deduction.</param>
    /// <param name="nextWindowStart">
    /// When the full allowance returns. Set only when <paramref name="remaining"/> is zero.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="granted"/> or <paramref name="remaining"/> is negative,
    /// or <paramref name="nextWindowStart"/> is set while bytes remain.
    /// </exception>
    public QuotaConsumption(long granted, long remaining, DateTimeOffset? nextWindowStart)
    {
        if (granted < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(granted), granted, "Granted bytes cannot be negative.");
        }

        if (remaining < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(remaining), remaining, "Remaining bytes cannot be negative.");
        }

        if (nextWindowStart is not null && remaining != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(nextWindowStart),
                nextWindowStart,
                "The next window is scheduled only when the allowance is zero.");
        }

        Granted = granted;
        Remaining = remaining;
        NextWindowStart = nextWindowStart;
    }

    /// <summary>Bytes deducted for this call.</summary>
    public long Granted { get; }

    /// <summary>Bytes left in the current window.</summary>
    public long Remaining { get; }

    /// <summary>True when this call closed the window or found it already closed.</summary>
    public bool Exhausted => NextWindowStart is not null;

    /// <summary>When the full allowance returns. Null while the window still has bytes.</summary>
    public DateTimeOffset? NextWindowStart { get; }
}

/// <summary>
/// Pause decision for a quota stop.
/// <see cref="Attempts"/> is the count already stored on the job and is not increased.
/// <see cref="Segments"/> is the caller's map, unchanged.
/// This value does not modify a job, a segment, or a file.
/// </summary>
public readonly record struct QuotaPause
{
    /// <summary>
    /// Stores a pause. The state is <see cref="DownloadState.Paused"/> and the reason is <see cref="QuotaPauseReason.Quota"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="state"/> is not <see cref="DownloadState.Paused"/>,
    /// <paramref name="reason"/> is not <see cref="QuotaPauseReason.Quota"/>,
    /// or <paramref name="attempts"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="segments"/> is null.</exception>
    public QuotaPause(
        DownloadState state,
        QuotaPauseReason reason,
        DateTimeOffset resumeAt,
        int attempts,
        IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (state != DownloadState.Paused)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "A quota stop pauses the download.");
        }

        if (reason != QuotaPauseReason.Quota)
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "A quota stop uses the Quota reason.");
        }

        if (attempts < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(attempts), attempts, "Attempts cannot be negative.");
        }

        State = state;
        Reason = reason;
        ResumeAt = resumeAt;
        Attempts = attempts;
        Segments = segments;
    }

    /// <summary>Lifecycle state the caller can store. A quota stop uses <see cref="DownloadState.Paused"/>.</summary>
    public DownloadState State { get; }

    /// <summary>Why the download stopped. A quota stop uses <see cref="QuotaPauseReason.Quota"/>.</summary>
    public QuotaPauseReason Reason { get; }

    /// <summary>When the next window opens and reading may continue.</summary>
    public DateTimeOffset ResumeAt { get; }

    /// <summary>Attempt count copied from the job. This value is not an increment.</summary>
    public int Attempts { get; }

    /// <summary>Segment map copied by reference. The segment objects are not modified.</summary>
    public IReadOnlyList<Segment> Segments { get; }

    /// <summary>
    /// Builds a <see cref="DownloadState.Paused"/> decision with <see cref="QuotaPauseReason.Quota"/>.
    /// <paramref name="job"/> is not modified, so <see cref="DownloadJob.Attempts"/> stays as it is.
    /// <paramref name="segments"/> is copied. The segment objects stay as they are.
    /// This method does not delete or truncate a file and does not send a request.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="job"/> or <paramref name="segments"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="segments"/> contains a null segment.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="DownloadJob.Attempts"/> is negative.</exception>
    public static QuotaPause For(DownloadJob job, IReadOnlyList<Segment> segments, DateTimeOffset resumeAt)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        var copy = new Segment[segments.Count];
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            ArgumentNullException.ThrowIfNull(segment, nameof(segments));
            copy[index] = segment;
        }

        return new QuotaPause(DownloadState.Paused, QuotaPauseReason.Quota, resumeAt, job.Attempts, copy);
    }
}

/// <summary>
/// Shared byte allowance for every worker.
/// <see cref="TryConsume"/> deducts from the current window.
/// When the allowance reaches zero, the next window opens at the current time plus the window length.
/// After <see cref="TimeProvider"/> moves to that instant, the full allowance is available again.
/// Production code can pass <see cref="TimeProvider.System"/>.
/// This type does not open a socket, a database, or a file, and it does not change <see cref="DownloadJob.Attempts"/>.
/// </summary>
public sealed class QuotaGovernor
{
    private readonly long _allowanceBytes;
    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly object _sync = new();
    private long _remaining;
    private DateTimeOffset? _resumeAt;

    /// <summary>
    /// Stores an allowance that refills on <paramref name="window"/>.
    /// The clock is <see cref="TimeProvider.System"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="allowanceBytes"/> is not greater than zero, or <paramref name="window"/> is not longer than zero.
    /// </exception>
    public QuotaGovernor(long allowanceBytes, TimeSpan window)
        : this(allowanceBytes, window, TimeProvider.System)
    {
    }

    /// <summary>
    /// Stores an allowance that refills on <paramref name="window"/>.
    /// Tests pass a <see cref="TimeProvider"/> that moves without waiting on the real clock.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="allowanceBytes"/> is not greater than zero, or <paramref name="window"/> is not longer than zero.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is null.</exception>
    public QuotaGovernor(long allowanceBytes, TimeSpan window, TimeProvider timeProvider)
    {
        if (allowanceBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(allowanceBytes),
                allowanceBytes,
                "The quota allowance must be greater than zero.");
        }

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(window),
                window,
                "The quota window must be longer than zero.");
        }

        ArgumentNullException.ThrowIfNull(timeProvider);

        _allowanceBytes = allowanceBytes;
        _window = window;
        _time = timeProvider;
        _remaining = allowanceBytes;
    }

    /// <summary>Bytes still available in the current window. The full allowance after the next window opens.</summary>
    public long Remaining
    {
        get
        {
            lock (_sync)
            {
                RefillIfWindowOpen();
                return _remaining;
            }
        }
    }

    /// <summary>
    /// When the next window opens. Null while the current window still has bytes.
    /// </summary>
    public DateTimeOffset? NextWindowStart
    {
        get
        {
            lock (_sync)
            {
                RefillIfWindowOpen();
                return _resumeAt;
            }
        }
    }

    /// <summary>
    /// Deducts up to <paramref name="byteCount"/> from the current window.
    /// A request larger than the remainder takes only what is left and closes the window.
    /// The next window is the current time plus the window length. A later call does not push that instant.
    /// When the clock reaches it, the full allowance is available again.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="byteCount"/> is not greater than zero.</exception>
    public QuotaConsumption TryConsume(long byteCount)
    {
        if (byteCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(byteCount),
                byteCount,
                "Byte count must be greater than zero.");
        }

        lock (_sync)
        {
            RefillIfWindowOpen();

            var granted = byteCount < _remaining ? byteCount : _remaining;
            _remaining -= granted;
            if (_remaining == 0)
            {
                _resumeAt ??= _time.GetUtcNow() + _window;
            }

            return new QuotaConsumption(granted, _remaining, _resumeAt);
        }
    }

    /// <summary>
    /// Returns bytes reserved by <see cref="TryConsume"/> that were not written.
    /// Bytes from a window that has already opened again are not added to the new allowance.
    /// </summary>
    internal void Release(long byteCount)
    {
        if (byteCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(byteCount), byteCount, "Byte count cannot be negative.");
        }

        if (byteCount == 0)
        {
            return;
        }

        lock (_sync)
        {
            var closedUntil = _resumeAt;
            RefillIfWindowOpen();
            if (closedUntil is not null && _resumeAt is null)
            {
                return;
            }

            var restored = _remaining + byteCount;
            if (restored > _allowanceBytes)
            {
                restored = _allowanceBytes;
            }

            _remaining = restored;
            if (_remaining > 0)
            {
                _resumeAt = null;
            }
        }
    }

    private void RefillIfWindowOpen()
    {
        if (_resumeAt is not DateTimeOffset resumeAt)
        {
            return;
        }

        if (_time.GetUtcNow() >= resumeAt)
        {
            _remaining = _allowanceBytes;
            _resumeAt = null;
        }
    }
}
