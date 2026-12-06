using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.Intake;
using Idm.App.Resources;
using Idm.App.ViewModels;
using Idm.App.Views;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public sealed class ZipPreviewTests
{
    private const string KnownEntry = "notes/readme.txt";

    [Fact]
    public async Task LocalZipServedByHttpListener_ShowsTheKnownEntryName()
    {
        var payload = CreateZip(KnownEntry, payloadBytes: 70 * 1024);
        Assert.True(payload.Length > ZipPreview.TailLength);

        using var server = new LoopbackZipServer();
        using var stop = new CancellationTokenSource();
        var serve = server.ServeAsync(payload, stop.Token);
        using var reader = new HttpZipRangeReader();
        try
        {
            var result = await ZipPreview
                .ReadAsync(server.FileUri, reader, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(result.Available);
            Assert.Equal(KnownEntry, Assert.Single(result.EntryNames));
            Assert.Equal("bytes=-65536", server.Ranges[0]);
            Assert.InRange(server.BytesSent, 1, ZipPreview.TailLength);
            Assert.True(server.BytesSent < payload.Length);
        }
        finally
        {
            await StopAsync(server, stop, serve);
        }
    }

    [Fact]
    public async Task ResponseWithoutEocd_DoesNotThrowOutOfThePreview()
    {
        var payload = "this response has no end of central directory"u8.ToArray();

        using var server = new LoopbackZipServer();
        using var stop = new CancellationTokenSource();
        var serve = server.ServeAsync(payload, stop.Token);
        using var reader = new HttpZipRangeReader();
        try
        {
            var result = await ZipPreview
                .ReadAsync(server.FileUri, reader, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(result.Available);
            Assert.Empty(result.EntryNames);
        }
        finally
        {
            await StopAsync(server, stop, serve);
        }
    }

    [Fact]
    public async Task FailedPreview_ShowsUnavailableAndStillStartsTheDownload()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var directory = Path.Combine(Path.GetTempPath(), "idm-zip-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        using var server = new LoopbackZipServer();
        using var stop = new CancellationTokenSource();
        var serve = server.ServeAsync(payload, stop.Token);
        using var reader = new HttpZipRangeReader();
        try
        {
            var repository = new MemoryRepository();
            var viewModel = new DownloadInfoViewModel(
                server.FileUri.AbsoluteUri,
                Categories(directory),
                repository,
                new DownloadCoordinator(repository),
                startWhileDialogIsOpen: false,
                archiveReader: reader);

            viewModel.Open();
            viewModel.Start();

            Assert.True(viewModel.JobKept);
            Assert.Equal(DownloadState.Resolving, viewModel.Job?.State);
            Assert.Equal(UiText.Get("Dialog.ArchiveUnavailable"), await WaitForEntriesAsync(viewModel));
        }
        finally
        {
            await StopAsync(server, stop, serve);
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void FileInfoDialog_ShowsTheKnownEntryName()
    {
        RunOnSta(ShowKnownEntry);
    }

    private static void ShowKnownEntry()
    {
        var payload = CreateZip(KnownEntry, payloadBytes: 128);
        var directory = Path.Combine(Path.GetTempPath(), "idm-zip-dialog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var server = new LoopbackZipServer();
        using var stop = new CancellationTokenSource();
        var serve = server.ServeAsync(payload, stop.Token);
        using var reader = new HttpZipRangeReader();
        DownloadInfoWindow? window = null;
        try
        {
            var repository = new MemoryRepository();
            var viewModel = new DownloadInfoViewModel(
                server.FileUri.AbsoluteUri,
                Categories(directory),
                repository,
                new DownloadCoordinator(repository),
                startWhileDialogIsOpen: false,
                archiveReader: reader);
            window = new DownloadInfoWindow(viewModel);
            window.Show();

            var deadline = Environment.TickCount64 + 5000;
            while (!viewModel.ArchiveEntries.Contains(KnownEntry, StringComparison.Ordinal)
                   && Environment.TickCount64 < deadline)
            {
                PumpDispatcher();
            }

            Assert.Contains(KnownEntry, viewModel.ArchiveEntries, StringComparison.Ordinal);
            Assert.Contains("الأرشيف", FindBlockTexts(window));
            Assert.Contains(KnownEntry, FindBlockTexts(window));
            viewModel.Start();
            Assert.True(viewModel.JobKept);
            Assert.Equal(DownloadState.Resolving, viewModel.Job?.State);
        }
        finally
        {
            window?.Close();
            PumpDispatcher();
            stop.Cancel();
            server.Dispose();
            serve.Wait(TimeSpan.FromSeconds(5));
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task<string> WaitForEntriesAsync(DownloadInfoViewModel viewModel)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (viewModel.ArchiveEntries.Length == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        return viewModel.ArchiveEntries;
    }

    private static async Task StopAsync(LoopbackZipServer server, CancellationTokenSource stop, Task serve)
    {
        stop.Cancel();
        server.Dispose();
        await serve.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static byte[] CreateZip(string entryName, int payloadBytes)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression);
            using var stream = entry.Open();
            var chunk = new byte[4096];
            for (var index = 0; index < chunk.Length; index++)
            {
                chunk[index] = (byte)(index * 17);
            }

            var remaining = payloadBytes;
            while (remaining > 0)
            {
                var count = Math.Min(chunk.Length, remaining);
                stream.Write(chunk, 0, count);
                remaining -= count;
            }
        }

        return memory.ToArray();
    }

    private static Category[] Categories(string root)
    {
        return
        [
            new Category(Guid.NewGuid(), "Compressed", ["zip"], Path.Combine(root, "Compressed"), false),
            new Category(Guid.NewGuid(), "General", [], Path.Combine(root, "General"), false),
        ];
    }

    private static List<string> FindBlockTexts(DependencyObject root)
    {
        var texts = new List<string>();
        CollectBlocks(root, texts);
        return texts;
    }

    private static void CollectBlocks(DependencyObject root, List<string> texts)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock block)
            {
                texts.Add(block.Text);
            }

            if (child is DependencyObject node)
            {
                CollectBlocks(node, texts);
            }
        }
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.InvokeAsync(
            () => frame.Continue = false,
            DispatcherPriority.Background);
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
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private sealed class LoopbackZipServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly List<string?> _ranges = [];
        private long _bytesSent;

        public LoopbackZipServer()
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

        public Uri FileUri => new($"{Prefix}notes/readme.zip");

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

        public long BytesSent
        {
            get
            {
                lock (_ranges)
                {
                    return _bytesSent;
                }
            }
        }

        public async Task ServeAsync(byte[] file, CancellationToken cancellationToken)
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

                var range = context.Request.Headers["Range"];
                lock (_ranges)
                {
                    _ranges.Add(range);
                }

                if (!TrySlice(file, range, out var start, out var body))
                {
                    context.Response.StatusCode = 416;
                    context.Response.Close();
                    continue;
                }

                lock (_ranges)
                {
                    _bytesSent += body.Length;
                }

                var end = start + body.Length - 1;
                context.Response.StatusCode = 206;
                context.Response.ProtocolVersion = HttpVersion.Version11;
                context.Response.KeepAlive = true;
                context.Response.AddHeader(
                    "Content-Range",
                    string.Create(CultureInfo.InvariantCulture, $"bytes {start}-{end}/{file.Length}"));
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
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _listener.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private int _disposed;

        private static bool TrySlice(byte[] file, string? range, out long start, out byte[] body)
        {
            start = 0;
            body = [];
            if (string.IsNullOrWhiteSpace(range)
                || !range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var spec = range["bytes=".Length..];
            var dash = spec.IndexOf('-');
            if (dash < 0)
            {
                return false;
            }

            var left = spec[..dash];
            var right = spec[(dash + 1)..];
            if (left.Length == 0)
            {
                if (!long.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out var suffix)
                    || suffix <= 0
                    || file.Length == 0)
                {
                    return false;
                }

                var length = (int)Math.Min(file.Length, suffix);
                start = file.Length - length;
                body = file[(int)start..];
                return true;
            }

            if (!long.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out start)
                || start < 0
                || start >= file.Length)
            {
                return false;
            }

            var end = (long)file.Length - 1;
            if (right.Length > 0
                && !long.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out end))
            {
                return false;
            }

            if (end >= file.Length)
            {
                end = file.Length - 1;
            }

            if (end < start)
            {
                return false;
            }

            body = file[(int)start..(int)(end + 1)];
            return true;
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

    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, (DownloadJob Job, IReadOnlyList<Segment> Segments)> _jobs = [];

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs[job.Id] = (job, segments);
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs[job.Id] = (job, segments);
        }

        public void Remove(Guid id) => _jobs.Remove(id);

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => _jobs.TryGetValue(id, out var stored) ? stored : null;

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
        {
            var matches = new List<DownloadJob>();
            foreach (var stored in _jobs.Values)
            {
                if (stored.Job.State == state)
                {
                    matches.Add(stored.Job);
                }
            }

            return matches;
        }

        public IReadOnlyList<DownloadJob> List()
        {
            var jobs = new List<DownloadJob>(_jobs.Count);
            foreach (var stored in _jobs.Values)
            {
                jobs.Add(stored.Job);
            }

            return jobs;
        }
    }
}
