using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Idm.Engine.IO;
using Idm.Engine.Protocols;

namespace Idm.Engine.Workers;

/// <summary>
/// Copies one byte range from a protocol client into one file.
/// Checkpoints call <see cref="OffsetFileWriter.FlushAsync"/> at most twice a second.
/// A successful pass flushes once more even when that interval has not elapsed.
/// Cancellation stops the read and keeps the file at the last successful flush.
/// A <see cref="ResumeRejectedException"/> stops the pass without trimming the file and without reading from byte 0 again.
/// </summary>
public sealed class DownloadWorker
{
    /// <summary>Minimum time between checkpoints. Two checkpoints a second is the fastest allowed rate.</summary>
    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Downloads <paramref name="address"/> from <paramref name="start"/> through <paramref name="end"/>
    /// into <paramref name="destinationPath"/>.
    /// A null end reads through the last byte the server sends.
    /// The file is not preallocated to the remote size.
    /// </summary>
    /// <param name="progress">
    /// Notified after each flush. <see cref="DownloadProgress.Received"/> is the flushed byte count.
    /// </param>
    /// <exception cref="ResumeRejectedException">
    /// The server returned 200 OK for a start greater than zero.
    /// The destination file is left as it was, and this method does not send another request from byte 0.
    /// </exception>
    public async Task DownloadAsync(
        IProtocolClient client,
        string destinationPath,
        Uri address,
        long start,
        long? end,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(address);

        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Start must be zero or greater.");
        }

        if (end is long inclusiveEnd && inclusiveEnd < start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(end),
                end,
                "End must be greater than or equal to start.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var total = RangeLength(start, end);
        EnsureDestination(destinationPath);
        var state = new PassState(new FileInfo(destinationPath).Length);
        var cancelled = false;
        ExceptionDispatchInfo? rejection = null;

        // The writer is disposed before a cancelled pass trims the file.
        // Dispose writes any staged tail, and the trim then puts the length back
        // on the last flush so those bytes are not left behind.
        // A rejected resume does not take that trim, and it does not open a second read at byte 0.
        using (var writer = new OffsetFileWriter(destinationPath))
        {
            ProtocolReadResult? result = null;
            try
            {
                result = await client
                    .ReadRangeAsync(address, start, end, cancellationToken)
                    .ConfigureAwait(false);
                await TransferAsync(
                        result.Content,
                        writer,
                        start,
                        total,
                        state,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (ResumeRejectedException ex)
            {
                rejection = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                if (result is not null)
                {
                    await result.DisposeAsync().ConfigureAwait(false);
                }

                await ObserveOutstandingReadAsync(state).ConfigureAwait(false);
            }
        }

        if (cancelled)
        {
            TrimPastFlush(destinationPath, state.FlushedEnd);
        }

        rejection?.Throw();
    }

    private static async Task TransferAsync(
        Stream content,
        OffsetFileWriter writer,
        long start,
        long? total,
        PassState state,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        var offset = start;
        var pending = 0L;
        var clock = Stopwatch.StartNew();
        var lastCheckpoint = TimeSpan.Zero;

        while (true)
        {
            var count = buffer.Length;
            if (total is long expected)
            {
                var remaining = expected - (state.Received + pending);
                if (remaining <= 0)
                {
                    break;
                }

                if (remaining < count)
                {
                    count = (int)remaining;
                }
            }

            var readTask = content.ReadAsync(buffer.AsMemory(0, count), cancellationToken).AsTask();
            state.OutstandingRead = readTask;

            while (!readTask.IsCompleted && pending > 0)
            {
                var dueIn = CheckpointInterval - (clock.Elapsed - lastCheckpoint);
                if (dueIn <= TimeSpan.Zero)
                {
                    pending = await CheckpointAsync(
                            writer,
                            start,
                            pending,
                            total,
                            state,
                            progress,
                            cancellationToken,
                            flushEvenIfEmpty: false)
                        .ConfigureAwait(false);
                    lastCheckpoint = clock.Elapsed;
                    continue;
                }

                var checkpointTurn = await WaitForCheckpointTurnAsync(readTask, dueIn, cancellationToken)
                    .ConfigureAwait(false);
                if (checkpointTurn && pending > 0 && clock.Elapsed - lastCheckpoint >= CheckpointInterval)
                {
                    pending = await CheckpointAsync(
                            writer,
                            start,
                            pending,
                            total,
                            state,
                            progress,
                            cancellationToken,
                            flushEvenIfEmpty: false)
                        .ConfigureAwait(false);
                    lastCheckpoint = clock.Elapsed;
                }
            }

            var read = await readTask.ConfigureAwait(false);
            state.OutstandingRead = null;
            if (read == 0)
            {
                break;
            }

            await writer
                .WriteAsync(offset, buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            offset += read;
            pending += read;

            if (pending > 0 && clock.Elapsed - lastCheckpoint >= CheckpointInterval)
            {
                pending = await CheckpointAsync(
                        writer,
                        start,
                        pending,
                        total,
                        state,
                        progress,
                        cancellationToken,
                        flushEvenIfEmpty: false)
                    .ConfigureAwait(false);
                lastCheckpoint = clock.Elapsed;
            }
        }

        await CheckpointAsync(
                writer,
                start,
                pending,
                total,
                state,
                progress,
                cancellationToken,
                flushEvenIfEmpty: true)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until the checkpoint interval elapses or <paramref name="readTask"/> finishes.
    /// Returns true when the interval elapsed.
    /// </summary>
    private static async Task<bool> WaitForCheckpointTurnAsync(
        Task readTask,
        TimeSpan dueIn,
        CancellationToken cancellationToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var delayTask = Task.Delay(dueIn, delayCts.Token);
        try
        {
            var winner = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);
            if (winner != delayTask)
            {
                return false;
            }

            await delayTask.ConfigureAwait(false);
            return true;
        }
        finally
        {
            delayCts.Cancel();
            try
            {
                await delayTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The wait ended because the read finished or the download was cancelled.
            }
        }
    }

    private static async Task<long> CheckpointAsync(
        OffsetFileWriter writer,
        long start,
        long pending,
        long? total,
        PassState state,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken,
        bool flushEvenIfEmpty)
    {
        if (pending == 0 && !flushEvenIfEmpty)
        {
            return 0;
        }

        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (pending > 0)
        {
            state.Received += pending;
            var writtenEnd = start + state.Received;
            if (writtenEnd > state.FlushedEnd)
            {
                state.FlushedEnd = writtenEnd;
            }
        }

        progress?.Report(new DownloadProgress(state.Received, total));
        return 0;
    }

    private static async Task ObserveOutstandingReadAsync(PassState state)
    {
        var outstanding = state.OutstandingRead;
        state.OutstandingRead = null;
        if (outstanding is null)
        {
            return;
        }

        try
        {
            await outstanding.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException
            or IOException
            or ObjectDisposedException
            or HttpRequestException)
        {
            // Closing the response unblocks a read that cancellation already abandoned.
        }
    }

    private static void EnsureDestination(string path)
    {
        if (File.Exists(path))
        {
            return;
        }

        using (File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
        }
    }

    private static void TrimPastFlush(string path, long flushedEnd)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        if (stream.Length > flushedEnd)
        {
            stream.SetLength(flushedEnd);
        }
    }

    private static long? RangeLength(long start, long? end)
    {
        if (end is not long inclusiveEnd)
        {
            return null;
        }

        return inclusiveEnd - start + 1;
    }

    private sealed class PassState
    {
        public PassState(long flushedEnd)
        {
            FlushedEnd = flushedEnd;
        }

        public long Received { get; set; }

        public long FlushedEnd { get; set; }

        public Task<int>? OutstandingRead { get; set; }
    }
}
