namespace Idm.Engine.Protocols;

/// <summary>
/// A successful ranged read.
/// Disposing the result releases the response stream and the connection behind it.
/// </summary>
public sealed class ProtocolReadResult : IDisposable, IAsyncDisposable
{
    private readonly IDisposable _owner;
    private int _disposed;

    /// <summary>
    /// Wraps a response body. <paramref name="owner"/> is disposed with this result
    /// and is what returns the connection to the pool.
    /// <paramref name="rangeStart"/> is the first byte of this body in the remote file when the response said so.
    /// <paramref name="totalLength"/> is the full remote length when the response said so.
    /// </summary>
    internal ProtocolReadResult(
        Stream content,
        int statusCode,
        IDisposable owner,
        long? rangeStart = null,
        long? totalLength = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(owner);
        Content = content;
        StatusCode = statusCode;
        RangeStart = rangeStart;
        TotalLength = totalLength;
        _owner = owner;
    }

    /// <summary>Response body. It yields bytes as they arrive.</summary>
    public Stream Content { get; }

    /// <summary>
    /// Protocol status for this read.
    /// HTTP reports the response status code. A later FTP implementation can report its reply code.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>First byte of <see cref="Content"/> in the remote file, when the response included it.</summary>
    public long? RangeStart { get; }

    /// <summary>Full remote length, when the response included it.</summary>
    public long? TotalLength { get; }

    /// <summary>Releases the response stream and the connection that produced it.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _owner.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the response stream and the connection that produced it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_owner is IAsyncDisposable asyncOwner)
        {
            await asyncOwner.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            _owner.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}
