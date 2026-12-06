namespace Idm.Domain.Queues;

/// <summary>Whether a queue is the built-in main queue or one the user added.</summary>
public enum QueueKind
{
    /// <summary>The built-in queue. Its mode is always <see cref="QueueMode.Download"/>.</summary>
    Main,

    /// <summary>A queue the user added. It may download once or sync.</summary>
    Additional,
}

/// <summary>Download once, or keep the finished files and refresh them.</summary>
public enum QueueMode
{
    /// <summary>Transfer each file once.</summary>
    Download,

    /// <summary>Repeat the transfer and replace a file when the server copy changes.</summary>
    Sync,
}

/// <summary>
/// What happens after a queue or a scheduled grabber project finishes, when the user did not stop it.
/// </summary>
public enum QueueCompletion
{
    /// <summary>Leave the computer as it is.</summary>
    None,

    /// <summary>Hang up the dial-up connection.</summary>
    DisconnectModem,

    /// <summary>Shut the computer down.</summary>
    Shutdown,

    /// <summary>Start the file the user named for this queue.</summary>
    RunFile,

    /// <summary>
    /// Leave the program.
    /// The grabber scheduler requests this action. It does not exit the process itself.
    /// </summary>
    ExitProgram,
}

/// <summary>
/// One download queue. A main queue is always <see cref="QueueMode.Download"/>.
/// An additional queue may download once or sync. Mode is chosen only while the queue is built.
/// </summary>
public sealed record DownloadQueue
{
    /// <summary>
    /// Stores a queue.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="kind"/> is <see cref="QueueKind.Main"/> and <paramref name="mode"/> is not <see cref="QueueMode.Download"/>.
    /// </exception>
    public DownloadQueue(
        Guid id,
        string name,
        QueueKind kind,
        QueueMode mode,
        int parallelFiles,
        DateTimeOffset? startAt = null,
        DateTimeOffset? stopAt = null,
        int? everyMinutes = null,
        int? maxAttempts = null,
        QueueCompletion onComplete = QueueCompletion.None,
        bool forceTerminate = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Queue kind is not defined.");
        }

        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Queue mode is not defined.");
        }

        if (kind == QueueKind.Main && mode != QueueMode.Download)
        {
            throw new ArgumentException("A main queue is always download mode.", nameof(mode));
        }

        if (parallelFiles < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelFiles), parallelFiles, "Parallel files cannot be negative.");
        }

        if (everyMinutes is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(everyMinutes), everyMinutes, "The repeat interval must be at least one minute.");
        }

        if (maxAttempts is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), maxAttempts, "The attempt cap cannot be negative.");
        }

        if (!Enum.IsDefined(onComplete))
        {
            throw new ArgumentOutOfRangeException(nameof(onComplete), onComplete, "Completion action is not defined.");
        }

        Id = id;
        Name = name;
        Kind = kind;
        Mode = mode;
        ParallelFiles = parallelFiles;
        StartAt = startAt;
        StopAt = stopAt;
        EveryMinutes = everyMinutes;
        MaxAttempts = maxAttempts;
        OnComplete = onComplete;
        ForceTerminate = forceTerminate;
    }

    /// <summary>
    /// Builds the main queue. <paramref name="mode"/> must be <see cref="QueueMode.Download"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="mode"/> is <see cref="QueueMode.Sync"/>.</exception>
    public static DownloadQueue Main(
        Guid id,
        string name,
        int parallelFiles,
        QueueMode mode = QueueMode.Download,
        DateTimeOffset? startAt = null,
        DateTimeOffset? stopAt = null,
        int? everyMinutes = null,
        int? maxAttempts = null,
        QueueCompletion onComplete = QueueCompletion.None,
        bool forceTerminate = false)
    {
        return new DownloadQueue(
            id,
            name,
            QueueKind.Main,
            mode,
            parallelFiles,
            startAt,
            stopAt,
            everyMinutes,
            maxAttempts,
            onComplete,
            forceTerminate);
    }

    /// <summary>
    /// Builds an additional queue. <paramref name="mode"/> may be download or sync.
    /// </summary>
    public static DownloadQueue Additional(
        Guid id,
        string name,
        QueueMode mode,
        int parallelFiles,
        DateTimeOffset? startAt = null,
        DateTimeOffset? stopAt = null,
        int? everyMinutes = null,
        int? maxAttempts = null,
        QueueCompletion onComplete = QueueCompletion.None,
        bool forceTerminate = false)
    {
        return new DownloadQueue(
            id,
            name,
            QueueKind.Additional,
            mode,
            parallelFiles,
            startAt,
            stopAt,
            everyMinutes,
            maxAttempts,
            onComplete,
            forceTerminate);
    }

    /// <summary>Identity of this queue.</summary>
    public Guid Id { get; }

    /// <summary>Display name.</summary>
    public string Name { get; }

    /// <summary>Main or additional.</summary>
    public QueueKind Kind { get; }

    /// <summary>Download once, or sync. A main queue is always download.</summary>
    public QueueMode Mode { get; }

    /// <summary>Optional moment when the queue may start.</summary>
    public DateTimeOffset? StartAt { get; }

    /// <summary>Optional moment when the queue stops handing out new files. Independent of <see cref="StartAt"/>.</summary>
    public DateTimeOffset? StopAt { get; }

    /// <summary>Sync repeat, in minutes. Empty when the queue does not repeat.</summary>
    public int? EveryMinutes { get; }

    /// <summary>How many files this queue runs at once.</summary>
    public int ParallelFiles { get; }

    /// <summary>Attempt cap for one file. Null means no cap.</summary>
    public int? MaxAttempts { get; }

    /// <summary>Action after the queue finishes.</summary>
    public QueueCompletion OnComplete { get; }

    /// <summary>
    /// When shutting down, end other processes first. Stored only when the user asks for it.
    /// </summary>
    public bool ForceTerminate { get; }
}
