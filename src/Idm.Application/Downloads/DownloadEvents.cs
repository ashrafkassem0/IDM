using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// In-memory <see cref="IDownloadEvents"/>.
/// One job id is published once. A listener that throws is logged and skipped.
/// This type does not start a virus scanner and does not open a file.
/// </summary>
public sealed class DownloadEvents : IDownloadEvents
{
    private readonly IDownloadEventLogger _logger;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _published = [];

    /// <summary>
    /// Creates a publisher that logs listener failures through <paramref name="logger"/>.
    /// </summary>
    public DownloadEvents(IDownloadEventLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public event EventHandler<DownloadCompletedEventArgs>? DownloadCompleted;

    /// <inheritdoc />
    public void PublishCompleted(DownloadJob job, string finalPath, bool virusScanningEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);

        DownloadCompletedEventArgs notice;
        EventHandler<DownloadCompletedEventArgs>? handler;
        lock (_gate)
        {
            if (!_published.Add(job.Id))
            {
                return;
            }

            job.State = virusScanningEnabled ? DownloadState.Scanning : DownloadState.Completed;
            notice = new DownloadCompletedEventArgs(job.Id, finalPath, DateTimeOffset.UtcNow);
            handler = DownloadCompleted;
        }

        if (handler is null)
        {
            return;
        }

        foreach (var listener in handler.GetInvocationList())
        {
            if (listener is not EventHandler<DownloadCompletedEventArgs> callback)
            {
                continue;
            }

            try
            {
                callback.Invoke(this, notice);
            }
            catch (Exception exception)
            {
                _logger.LogError(DescribeListenerFailure(job.Id, exception), exception);
            }
        }
    }

    /// <summary>
    /// Log line for a listener failure. The finished path is not a parameter, so it cannot appear here.
    /// </summary>
    private static string DescribeListenerFailure(Guid jobId, Exception exception)
    {
        return $"A download completion listener failed for job {jobId:D} ({exception.GetType().Name}).";
    }
}
