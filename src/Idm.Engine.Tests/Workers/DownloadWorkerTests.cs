using System.Net;
using System.Net.Sockets;
using Idm.Domain.Downloads;
using Idm.Engine.Protocols;
using Idm.Engine.Workers;
using Xunit;

namespace Idm.Engine.Tests.Workers;

public class DownloadWorkerTests
{
    [Fact]
    public async Task CompletedDownload_MatchesPayloadBytes()
    {
        var payload = Enumerable.Range(0, 300).Select(value => (byte)(value * 17)).ToArray();
        var path = Path.GetTempFileName();
        using var server = new LoopbackServer();
        using var client = new HttpRangeClient();
        var progress = new ProgressCapture();
        var serve = server.ServeAsync(payload, WriteAllAsync, CancellationToken.None);

        try
        {
            var worker = new DownloadWorker();
            await worker
                .DownloadAsync(
                    client,
                    path,
                    server.FileUri,
                    start: 0,
                    end: payload.Length - 1,
                    progress,
                    CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(payload, await File.ReadAllBytesAsync(path));
            Assert.Equal(payload.LongLength, progress.Last.Received);
            Assert.Equal(payload.LongLength, progress.Last.Total);
        }
        finally
        {
            server.Dispose();
            await ObserveServerAsync(serve);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Cancellation_LeavesAShorterFileAndDoesNotThrow()
    {
        var payload = new byte[1024 * 1024];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index * 31);
        }

        var path = Path.GetTempFileName();
        using var server = new LoopbackServer();
        using var client = new HttpRangeClient();
        using var serverStop = new CancellationTokenSource();
        using var downloadStop = new CancellationTokenSource();
        var progress = new ProgressCapture();
        var serve = server.ServeAsync(payload, WriteSlowlyAsync, serverStop.Token);

        try
        {
            var worker = new DownloadWorker();
            var download = worker.DownloadAsync(
                client,
                path,
                server.FileUri,
                start: 0,
                end: null,
                progress,
                downloadStop.Token);

            await progress.ReceivedBytes.WaitAsync(TimeSpan.FromSeconds(10));
            downloadStop.Cancel();
            await download.WaitAsync(TimeSpan.FromSeconds(10));

            var file = await File.ReadAllBytesAsync(path);
            Assert.True(download.IsCompletedSuccessfully);
            Assert.InRange(file.Length, 1, payload.Length - 1);
            Assert.Equal((long)file.Length, progress.Last.Received);
            Assert.True(progress.Last.Received < payload.Length);
            Assert.Null(progress.Last.Total);
            Assert.Equal(payload.AsSpan(0, file.Length).ToArray(), file);
        }
        finally
        {
            downloadStop.Cancel();
            serverStop.Cancel();
            server.Dispose();
            await ObserveServerAsync(serve);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RejectedResume_KeepsExistingBytesAndDoesNotRetryFromZero()
    {
        var existing = new byte[600];
        for (var index = 0; index < existing.Length; index++)
        {
            existing[index] = (byte)(index % 251);
        }

        var rejectedBody = new byte[] { 9, 8, 7, 6, 5 };
        var path = Path.GetTempFileName();
        await File.WriteAllBytesAsync(path, existing);

        using var server = new LoopbackServer();
        using var client = new HttpRangeClient();
        using var serverStop = new CancellationTokenSource();
        var progress = new ProgressCapture();
        const int attempts = 4;
        var job = new DownloadJob(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            server.FileUri.AbsoluteUri,
            path,
            path + ".final",
            DownloadProtocol.Http,
            DownloadState.Downloading,
            totalBytes: 5000,
            receivedBytes: existing.Length,
            attempts: attempts);
        var serve = server.ServeIgnoringRangeAsync(200, rejectedBody, serverStop.Token);

        try
        {
            var worker = new DownloadWorker();
            var exception = await Assert.ThrowsAsync<ResumeRejectedException>(() =>
                worker.DownloadAsync(
                    client,
                    path,
                    server.FileUri,
                    start: existing.Length,
                    end: null,
                    progress,
                    CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(10)));

            var failure = ResumeRejectedException.FailureFor(job);
            var saved = await File.ReadAllBytesAsync(path);

            Assert.Equal(existing.Length, exception.Start);
            Assert.Equal(ResumeRejectionReason.ResumeNotSupported, exception.Reason);
            Assert.Equal(DownloadState.Failed, failure.State);
            Assert.Equal(ResumeRejectionReason.ResumeNotSupported, failure.Reason);
            Assert.Equal(attempts, failure.Attempts);
            Assert.Equal(attempts, job.Attempts);
            Assert.Equal(DownloadState.Downloading, job.State);
            Assert.Equal(existing, saved);
            Assert.Equal(0, progress.Last.Received);
            Assert.Equal(1, server.RequestCount);
            Assert.Equal("bytes=600-", Assert.Single(server.Ranges));
        }
        finally
        {
            serverStop.Cancel();
            server.Dispose();
            await ObserveServerAsync(serve);
            File.Delete(path);
        }
    }

    private static Task WriteAllAsync(Stream stream, byte[] body, CancellationToken cancellationToken)
    {
        return stream.WriteAsync(body, cancellationToken).AsTask();
    }

    private static async Task WriteSlowlyAsync(Stream stream, byte[] body, CancellationToken cancellationToken)
    {
        const int chunkSize = 8192;
        for (var offset = 0; offset < body.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, body.Length - offset);
            await stream.WriteAsync(body.AsMemory(offset, count), cancellationToken);
            await stream.FlushAsync(cancellationToken);
            if (offset + count < body.Length)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }
    }

    private static async Task ObserveServerAsync(Task serve)
    {
        try
        {
            await serve.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is OperationCanceledException
            or IOException
            or ObjectDisposedException
            or HttpListenerException
            or TimeoutException)
        {
        }
    }

    private sealed class ProgressCapture : IProgress<DownloadProgress>
    {
        private readonly TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DownloadProgress Last { get; private set; }

        public Task ReceivedBytes => _received.Task;

        public void Report(DownloadProgress value)
        {
            Last = value;
            if (value.Received > 0)
            {
                _received.TrySetResult();
            }
        }
    }

    private sealed class LoopbackServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly List<string?> _ranges = new();
        private int _requestCount;
        private int _disposed;

        public LoopbackServer()
        {
            Port = ReserveLoopbackPort();
            _listener = new HttpListener();
            _listener.Prefixes.Add(Prefix);
            try
            {
                _listener.Start();
            }
            catch
            {
                _listener.Close();
                throw;
            }
        }

        public int Port { get; }

        public string Prefix => $"http://127.0.0.1:{Port}/";

        public Uri FileUri => new($"{Prefix}file");

        public int RequestCount
        {
            get
            {
                lock (_ranges)
                {
                    return _requestCount;
                }
            }
        }

        public IReadOnlyList<string?> Ranges
        {
            get
            {
                lock (_ranges)
                {
                    return _ranges.ToArray();
                }
            }
        }

        public async Task ServeIgnoringRangeAsync(int statusCode, byte[] body, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync().WaitAsync(cancellationToken);
                }
                catch (Exception ex) when (ex is ObjectDisposedException
                    or HttpListenerException
                    or OperationCanceledException)
                {
                    return;
                }

                lock (_ranges)
                {
                    _requestCount++;
                    _ranges.Add(context.Request.Headers["Range"]);
                }

                context.Response.StatusCode = statusCode;
                context.Response.ProtocolVersion = HttpVersion.Version11;
                context.Response.KeepAlive = true;
                context.Response.ContentLength64 = body.Length;
                try
                {
                    await context.Response.OutputStream.WriteAsync(body, cancellationToken);
                    context.Response.OutputStream.Close();
                    context.Response.Close();
                }
                catch (Exception ex) when (ex is IOException
                    or HttpListenerException
                    or ObjectDisposedException
                    or OperationCanceledException)
                {
                    try
                    {
                        context.Response.Abort();
                    }
                    catch (Exception)
                    {
                        // The client closed the socket after rejecting the status.
                    }
                }
            }
        }

        public async Task ServeAsync(
            byte[] body,
            Func<Stream, byte[], CancellationToken, Task> writeBody,
            CancellationToken cancellationToken)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is ObjectDisposedException
                or HttpListenerException
                or OperationCanceledException)
            {
                return;
            }

            context.Response.StatusCode = 200;
            context.Response.ProtocolVersion = HttpVersion.Version11;
            context.Response.KeepAlive = true;
            context.Response.ContentLength64 = body.Length;
            try
            {
                await writeBody(context.Response.OutputStream, body, cancellationToken);
                context.Response.OutputStream.Close();
                context.Response.Close();
            }
            catch (Exception ex) when (ex is IOException
                or HttpListenerException
                or ObjectDisposedException
                or OperationCanceledException)
            {
                try
                {
                    context.Response.Abort();
                }
                catch (Exception)
                {
                    // The client already closed the socket.
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _listener.Stop();
            }
            finally
            {
                _listener.Close();
            }
        }

        private static int ReserveLoopbackPort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }
    }
}
