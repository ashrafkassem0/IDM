using Microsoft.Win32.SafeHandles;

namespace Idm.Engine.IO;

/// <summary>
/// Writes bytes into a pre-created file at an explicit offset.
/// A known total length is reserved once. An unknown length is not preallocated.
/// Staged bytes are written with <see cref="RandomAccess"/> at that offset, not appended.
/// <see cref="FlushAsync"/> finishes by flushing those bytes to disk.
/// </summary>
public sealed class OffsetFileWriter : IDisposable
{
    private const int BufferSize = 65536;

    private readonly SafeFileHandle _handle;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly object _sync = new();
    private long _stagedOffset;
    private int _stagedCount;
    private int _disposed;

    /// <summary>
    /// Opens an existing file for positioned writes.
    /// </summary>
    /// <param name="path">Path of the pre-created file.</param>
    /// <param name="totalLength">
    /// Length to reserve when the download size is known.
    /// Null leaves the file to grow only as flushed bytes extend it.
    /// </param>
    public OffsetFileWriter(string path, long? totalLength = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (totalLength is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(totalLength),
                totalLength,
                "Total length cannot be negative.");
        }

        SafeFileHandle? handle = null;
        try
        {
            handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Write,
                FileShare.ReadWrite,
                FileOptions.None);

            if (totalLength is long length)
            {
                RandomAccess.SetLength(handle, length);
            }

            _handle = handle;
            handle = null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    /// <summary>
    /// Stages <paramref name="buffer"/> at <paramref name="fileOffset"/>.
    /// A partial buffer stays invisible to a new reader until <see cref="FlushAsync"/>.
    /// </summary>
    public ValueTask WriteAsync(
        long fileOffset,
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (fileOffset < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fileOffset),
                fileOffset,
                "Offset must be zero or greater.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (buffer.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        lock (_sync)
        {
            ThrowIfDisposed();
            Stage(fileOffset, buffer.Span);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Writes staged bytes at their offsets, then flushes the file to disk.
    /// The task completes only after <see cref="RandomAccess.FlushToDisk"/> returns.
    /// </summary>
    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ThrowIfDisposed();
            WriteStagedBytes();
            RandomAccess.FlushToDisk(_handle);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Closes the file handle. A second call does nothing and does not throw.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            lock (_sync)
            {
                try
                {
                    WriteStagedBytes();
                }
                finally
                {
                    _handle.Dispose();
                }
            }
        }
        catch (Exception)
        {
            // Dispose must not throw. A failed final write still leaves the writer closed.
        }

        GC.SuppressFinalize(this);
    }

    private void Stage(long fileOffset, ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            if (_stagedCount > 0 && fileOffset != _stagedOffset + _stagedCount)
            {
                WriteStagedBytes();
            }

            if (_stagedCount == 0)
            {
                _stagedOffset = fileOffset;
            }

            var space = _buffer.Length - _stagedCount;
            var take = Math.Min(space, buffer.Length);
            buffer[..take].CopyTo(_buffer.AsSpan(_stagedCount));
            _stagedCount += take;
            fileOffset += take;
            buffer = buffer[take..];

            if (_stagedCount == _buffer.Length)
            {
                WriteStagedBytes();
            }
        }
    }

    private void WriteStagedBytes()
    {
        if (_stagedCount == 0)
        {
            return;
        }

        RandomAccess.Write(_handle, _buffer.AsSpan(0, _stagedCount), _stagedOffset);
        _stagedCount = 0;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}
