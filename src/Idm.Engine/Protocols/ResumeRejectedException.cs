using Idm.Domain.Downloads;

namespace Idm.Engine.Protocols;

/// <summary>
/// Why a resume read was rejected.
/// </summary>
public enum ResumeRejectionReason
{
    /// <summary>The server answered a resume request with 200 OK instead of 206 Partial Content.</summary>
    ResumeNotSupported,
}

/// <summary>
/// Job outcome for a rejected resume.
/// <see cref="Attempts"/> is the count already stored on the job and is not increased.
/// </summary>
public readonly record struct ResumeFailure
{
    /// <summary>
    /// Creates an outcome. This value does not change a job or a file.
    /// </summary>
    public ResumeFailure(DownloadState state, ResumeRejectionReason reason, int attempts)
    {
        if (attempts < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(attempts), attempts, "Attempts cannot be negative.");
        }

        State = state;
        Reason = reason;
        Attempts = attempts;
    }

    /// <summary>Lifecycle state the caller can store. A rejected resume uses <see cref="DownloadState.Failed"/>.</summary>
    public DownloadState State { get; }

    /// <summary>Why the resume stopped.</summary>
    public ResumeRejectionReason Reason { get; }

    /// <summary>Attempt count copied from the job. This value is not an increment.</summary>
    public int Attempts { get; }
}

/// <summary>
/// A resume request (start greater than zero) received HTTP 200 instead of 206.
/// The response body is not a successful read.
/// This type does not increment <see cref="DownloadJob.Attempts"/> and does not delete or truncate a file.
/// Starting the download over from byte 0 is a later user decision, not an engine retry.
/// </summary>
public sealed class ResumeRejectedException : Exception
{
    /// <summary>
    /// Creates an exception for a resume that started at <paramref name="start"/> and received 200 OK.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is not greater than zero.</exception>
    public ResumeRejectedException(long start)
        : base(CreateMessage(start))
    {
        Start = ValidateStart(start);
    }

    /// <summary>
    /// Creates an exception for a resume that started at <paramref name="start"/> and received 200 OK.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is not greater than zero.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="innerException"/> is null.</exception>
    public ResumeRejectedException(long start, Exception innerException)
        : base(CreateMessage(start), innerException)
    {
        ArgumentNullException.ThrowIfNull(innerException);
        Start = ValidateStart(start);
    }

    /// <summary>First byte that was requested. Always greater than zero for this failure.</summary>
    public long Start { get; }

    /// <summary>The server did not honor the byte range.</summary>
    public ResumeRejectionReason Reason => ResumeRejectionReason.ResumeNotSupported;

    /// <summary>
    /// Returns <see cref="DownloadState.Failed"/> with <see cref="ResumeRejectionReason.ResumeNotSupported"/>.
    /// <paramref name="job"/> is not modified, so <see cref="DownloadJob.Attempts"/> stays as it is.
    /// This method does not delete or truncate a file and does not send a request.
    /// </summary>
    public static ResumeFailure FailureFor(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new ResumeFailure(DownloadState.Failed, ResumeRejectionReason.ResumeNotSupported, job.Attempts);
    }

    private static long ValidateStart(long start)
    {
        if (start <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "A rejected resume starts after byte zero.");
        }

        return start;
    }

    private static string CreateMessage(long start)
    {
        return $"The server returned 200 OK for a resume starting at byte {start}. Resume requires 206 Partial Content, so the response was rejected.";
    }
}
