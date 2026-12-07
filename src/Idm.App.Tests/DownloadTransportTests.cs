using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Windows.Threading;
using Idm.App.Transfers;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.App.Tests;

public sealed class DownloadTransportTests
{
    [Fact]
    public void PauseAndResumeWritesTheWholeFile()
    {
        RunOnSta(PauseAndResume);
    }

    [Fact]
    public void PublicPageIsSavedFromTheInternet()
    {
        RunOnSta(DownloadExample);
    }

    private static void PauseAndResume()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-transfer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var payload = new byte[200 * 1024];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index * 17);
        }

        using var server = new HoldingServer(payload, holdAfter: 32 * 1024);
        var databasePath = Path.Combine(directory, "idm.db");
        try
        {
            using var database = new IdmDb(databasePath);
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            var job = new DownloadJob(
                Guid.NewGuid(),
                $"http://127.0.0.1:{server.Port}/file.bin",
                Path.Combine(directory, "file.part"),
                Path.Combine(directory, "file.bin"),
                DownloadProtocol.Http,
                DownloadState.Resolving);
            repository.Add(job, []);
            var viewModel = new MainViewModel(repository);
            using var transport = new DownloadTransport(repository, viewModel);
            viewModel.ShowSavedJob(job);

            WaitUntil(() => job.ReceivedBytes > 0 || job.State is DownloadState.Failed or DownloadState.Completed, TimeSpan.FromSeconds(15));
            Assert.Equal(DownloadState.Downloading, job.State);
            Assert.True(job.ReceivedBytes > 0);
            Assert.True(job.ReceivedBytes < payload.Length);

            Assert.Equal(1, viewModel.StopAll());
            server.Release();
            WaitUntil(() => job.State == DownloadState.Paused, TimeSpan.FromSeconds(10));
            Assert.Equal(DownloadState.Paused, job.State);
            Assert.True(new FileInfo(job.TempPath).Length > 0);
            Assert.True(new FileInfo(job.TempPath).Length < payload.Length);

            Assert.True(viewModel.Commands.Start.CanExecute(null));
            viewModel.Commands.Start.Execute(null);
            WaitUntil(() => job.State is DownloadState.Completed or DownloadState.Failed, TimeSpan.FromSeconds(20));
            Assert.Equal(DownloadState.Completed, job.State);
            Assert.Equal(payload, File.ReadAllBytes(job.FinalPath));
            Assert.False(File.Exists(job.TempPath));

            Assert.Equal(1, viewModel.DeleteCompleted());
            Assert.Empty(viewModel.Jobs);
            Assert.Equal(payload, File.ReadAllBytes(job.FinalPath));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }

            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void DownloadExample()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "idm.db");
        try
        {
            using var database = new IdmDb(databasePath);
            IDownloadRepository repository = new SqliteDownloadRepository(database);
            var job = new DownloadJob(
                Guid.NewGuid(),
                "https://example.com/",
                Path.Combine(directory, "example.part"),
                Path.Combine(directory, "example.html"),
                DownloadProtocol.Https,
                DownloadState.Resolving);
            repository.Add(job, []);
            var viewModel = new MainViewModel(repository);
            using var transport = new DownloadTransport(repository, viewModel);
            viewModel.ShowSavedJob(job);

            WaitUntil(
                () => job.State is DownloadState.Completed or DownloadState.Failed or DownloadState.Paused,
                TimeSpan.FromSeconds(40));
            Assert.Equal(DownloadState.Completed, job.State);
            var text = File.ReadAllText(job.FinalPath);
            Assert.Contains("Example Domain", text, StringComparison.Ordinal);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }

            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void WaitUntil(Func<bool> done, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!done() && DateTime.UtcNow < deadline)
        {
            PumpDispatcher();
            Thread.Sleep(40);
        }

        PumpDispatcher();
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(() => frame.Continue = false, DispatcherPriority.Background);
        Dispatcher.PushFrame(frame);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(90)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private sealed class HoldingServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly byte[] _payload;
        private readonly int _holdAfter;
        private readonly ManualResetEventSlim _release = new(false);
        private readonly CancellationTokenSource _stop = new();
        private int _disposed;

        public HoldingServer(byte[] payload, int holdAfter)
        {
            _payload = payload;
            _holdAfter = holdAfter;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }

        public int Port { get; }

        public void Release() => _release.Set();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _release.Set();
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
            _release.Dispose();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                    _ = Task.Run(() => Serve(client));
                }
            }
            catch (Exception)
            {
            }
        }

        private void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    using var stream = client.GetStream();
                    var request = ReadHeaders(stream);
                    var (start, end) = ParseRange(request);
                    var last = end ?? (_payload.Length - 1);
                    if (last >= _payload.Length)
                    {
                        last = _payload.Length - 1;
                    }

                    if (start > last)
                    {
                        start = last;
                    }

                    var count = last - start + 1;
                    var header = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 206 Partial Content\r\n"
                        + "Accept-Ranges: bytes\r\n"
                        + "Content-Type: application/octet-stream\r\n"
                        + "Content-Range: bytes "
                        + start.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "-"
                        + last.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "/"
                        + _payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "\r\nContent-Length: "
                        + count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "\r\nConnection: close\r\n\r\n");
                    stream.Write(header);
                    var offset = (int)start;
                    var sent = 0;
                    while (sent < count)
                    {
                        var take = (int)Math.Min(8192, count - sent);
                        if (start == 0 && count > 1 && sent >= _holdAfter && !_release.IsSet)
                        {
                            _release.Wait(_stop.Token);
                        }

                        stream.Write(_payload, offset, take);
                        offset += take;
                        sent += take;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static string ReadHeaders(NetworkStream stream)
        {
            var buffer = new byte[4096];
            var read = stream.Read(buffer, 0, buffer.Length);
            return Encoding.ASCII.GetString(buffer, 0, Math.Max(read, 0));
        }

        private static (long Start, long? End) ParseRange(string request)
        {
            const string marker = "Range: bytes=";
            var index = request.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return (0, null);
            }

            var value = request[(index + marker.Length)..];
            var lineEnd = value.IndexOf('\r');
            if (lineEnd >= 0)
            {
                value = value[..lineEnd];
            }

            var dash = value.IndexOf('-');
            if (dash <= 0 || !long.TryParse(value[..dash], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var start))
            {
                return (0, null);
            }

            long? end = null;
            var tail = value[(dash + 1)..];
            if (tail.Length > 0 && long.TryParse(tail, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedEnd))
            {
                end = parsedEnd;
            }

            return (start, end);
        }
    }
}
