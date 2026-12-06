using Idm.Domain.Secrets;

namespace Idm.Domain.Downloads;

/// <summary>
/// Transfer scheme stored on a job. This value does not open a connection.
/// </summary>
public enum DownloadProtocol
{
    Http,
    Https,
    Ftp,
    Mms,
}

/// <summary>
/// One download kept as data: identity, address, paths, progress, and resume markers.
/// This type does not open a socket, an HTTP client, or a file.
/// </summary>
public sealed class DownloadJob
{
    /// <summary>
    /// Stores a job. <see cref="State"/> defaults to <see cref="DownloadState.Created"/>.
    /// </summary>
    public DownloadJob(
        Guid id,
        string url,
        string tempPath,
        string finalPath,
        DownloadProtocol protocol,
        DownloadState state = DownloadState.Created,
        long totalBytes = 0,
        long receivedBytes = 0,
        Guid? queueId = null,
        int attempts = 0,
        string? etag = null,
        DateTimeOffset? lastModified = null,
        Guid? categoryId = null,
        string? secretRefId = null,
        string? scanResult = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(tempPath);
        ArgumentNullException.ThrowIfNull(finalPath);

        Id = id;
        Url = url;
        TempPath = tempPath;
        FinalPath = finalPath;
        Protocol = protocol;
        State = state;
        TotalBytes = totalBytes;
        ReceivedBytes = receivedBytes;
        QueueId = queueId;
        CategoryId = categoryId;
        Attempts = attempts;
        ETag = etag;
        LastModified = lastModified;
        SecretRefId = secretRefId;
        ScanResult = string.IsNullOrWhiteSpace(scanResult) ? null : scanResult.Trim();
    }

    /// <summary>Identity of this job.</summary>
    public Guid Id { get; set; }

    /// <summary>Lifecycle state. A new job starts at <see cref="DownloadState.Created"/>.</summary>
    public DownloadState State { get; set; }

    /// <summary>Download address, stored as text.</summary>
    public string Url { get; set; }

    /// <summary>Path of the partial file.</summary>
    public string TempPath { get; set; }

    /// <summary>Path of the finished file.</summary>
    public string FinalPath { get; set; }

    /// <summary>Size reported for the whole file.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Bytes received so far.</summary>
    public long ReceivedBytes { get; set; }

    /// <summary>Queue that owns this job, when it is still queued.</summary>
    public Guid? QueueId { get; set; }

    /// <summary>Category this job belongs to, when one was chosen. Empty when the job is uncategorized.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Attempts in the current cycle.</summary>
    public int Attempts { get; set; }

    /// <summary>Scheme of <see cref="Url"/>.</summary>
    public DownloadProtocol Protocol { get; set; }

    /// <summary>Entity tag used for a conditional resume.</summary>
    public string? ETag { get; set; }

    /// <summary>Last-modified time used for a conditional resume.</summary>
    public DateTimeOffset? LastModified { get; set; }

    private string? _secretRefId;

    /// <summary>
    /// Vault identifier for a site or proxy password.
    /// The password text is not stored on the job. Only <see cref="SecretId"/> values are accepted.
    /// </summary>
    public string? SecretRefId
    {
        get => _secretRefId;
        set
        {
            if (value is not null && !SecretId.IsValid(value))
            {
                throw new ArgumentException("The vault identifier is not valid.", nameof(value));
            }

            _secretRefId = value;
        }
    }

    /// <summary>
    /// Text written after an external scanner finishes.
    /// Null until a scan result is recorded. A failed scan does not remove the finished file.
    /// </summary>
    public string? ScanResult { get; set; }
}
