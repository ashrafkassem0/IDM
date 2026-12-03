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
    /// </summary>
    internal ProtocolReadResult(Stream content, int statusCode, IDisposable owner)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(owner);
        Content = content;
        StatusCode = statusCode;
        _owner = owner;
    }

    /// <summary>Response body. It yields bytes as they arrive.</summary>
    public Stream Content { get; }

    /// <summary>
    /// Protocol status for this read.
    /// HTTP reports the response status code. A later FTP implementation can report its reply code.
    /// </summary>
    public int StatusCode { get; }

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
