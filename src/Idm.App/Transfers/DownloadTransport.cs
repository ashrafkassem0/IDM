using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows.Threading;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Engine.Protocols;
using Idm.Engine.Workers;

namespace Idm.App.Transfers;

/// <summary>
/// Copies HTTP and HTTPS jobs onto disk.
/// Start, stop, and the file-info dialog publish <see cref="MainViewModel.JobUpdated"/>.
/// A pause cancels the read and keeps the last flushed bytes. Resume continues from that length.
/// </summary>
public sealed class DownloadTransport : IDisposable
{
    private readonly IDownloadRepository _repository;
    private readonly MainViewModel _viewModel;
    private readonly Dispatcher _dispatcher;
    private readonly HttpRangeClient _ranges = new();
    private readonly HttpClient _probe = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly DownloadWorker _worker = new();
    private readonly DownloadFinalizer _finalizer;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, CancellationTokenSource> _runs = [];
    private int _disposed;

    /// <summary>
    /// Listens to <paramref name="viewModel"/> and stores bytes through <paramref name="repository"/>.
    /// Call this on the window thread.
    /// </summary>
    public DownloadTransport(IDownloadRepository repository, MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(viewModel);
        _repository = repository;
        _viewModel = viewModel;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _finalizer = new DownloadFinalizer(repository, new DownloadEvents(new SilentLogger()));
        _probe.DefaultRequestHeaders.UserAgent.ParseAdd("InternetDownloadManager/1.0");
        viewModel.JobUpdated += OnJobUpdated;
    }

    /// <summary>Stops every active read and releases the clients.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _viewModel.JobUpdated -= OnJobUpdated;
        CancellationTokenSource[] runs;
        lock (_gate)
        {
            runs = _runs.Values.ToArray();
            _runs.Clear();
        }

        foreach (var run in runs)
        {
            run.Cancel();
        }

        _ranges.Dispose();
        _probe.Dispose();
    }

    private void OnJobUpdated(DownloadJob job)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (job.State is DownloadState.Paused or DownloadState.Failed or DownloadState.Completed)
        {
            Cancel(job.Id);
            return;
        }

        if (job.State == DownloadState.Resolving)
        {
            Start(job);
        }
    }

    private void Start(DownloadJob job)
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_runs.TryGetValue(job.Id, out var existing) && !existing.IsCancellationRequested)
            {
                return;
            }

            cts = new CancellationTokenSource();
            _runs[job.Id] = cts;
        }

        if (job.Protocol is not (DownloadProtocol.Http or DownloadProtocol.Https)
            || !Uri.TryCreate(job.Url, UriKind.Absolute, out var address)
            || address.Scheme is not ("http" or "https"))
        {
            Forget(job.Id, cts);
            Fail(job);
            return;
        }

        if (job.State == DownloadState.Resolving)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Resolved);
            Save(job, []);
            _viewModel.ShowJobUpdate(job);
        }

        _ = Task.Run(() => RunAsync(job, address, cts));
    }

    private async Task RunAsync(DownloadJob job, Uri address, CancellationTokenSource cts)
    {
        try
        {
            var token = cts.Token;
            var total = job.TotalBytes > 0 ? job.TotalBytes : await ProbeLengthAsync(address, token).ConfigureAwait(false);
            var start = ExistingLength(job.TempPath);
            if (total is long known && known > 0 && start >= known)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    if (IsCurrent(job.Id, cts))
                    {
                        Complete(job, known);
                    }
                }).Task.ConfigureAwait(false);
                return;
            }

            long? end = total is > 0 ? total.Value - 1 : null;
            EnsureFolder(job.TempPath);
            var progress = new DispatcherProgress(update =>
            {
                var received = start + update.Received;
                job.ReceivedBytes = received;
                if (total is long full && full > 0)
                {
                    job.TotalBytes = full;
                }

                _viewModel.Progress.Report(new JobProgressUpdate(
                    job.Id,
                    received,
                    job.TotalBytes > 0 ? job.TotalBytes : null));
                Save(job, SegmentsFor(job));
            }, _dispatcher);

            await _worker.DownloadAsync(
                    _ranges,
                    job.TempPath,
                    address,
                    start,
                    end,
                    progress,
                    token)
                .ConfigureAwait(false);

            var length = ExistingLength(job.TempPath);
            await _dispatcher.InvokeAsync(() =>
            {
                if (IsCurrent(job.Id, cts))
                {
                    Finish(job, length, total, token.IsCancellationRequested);
                }
            }).Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await FinishQuietlyAsync(job, cts, ExistingLength(job.TempPath), paused: true).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await FinishQuietlyAsync(job, cts, ExistingLength(job.TempPath), paused: false).ConfigureAwait(false);
        }
        finally
        {
            Forget(job.Id, cts);
            cts.Dispose();
        }
    }

    private void Finish(DownloadJob job, long length, long? probedTotal, bool cancelled)
    {
        if (!_viewModel.Jobs.Any(item => item.Id == job.Id))
        {
            return;
        }

        var total = job.TotalBytes > 0 ? job.TotalBytes : probedTotal ?? 0;
        if (total > 0)
        {
            job.TotalBytes = total;
        }

        job.ReceivedBytes = length;
        var reachedEnd = length > 0 && (total > 0 ? length >= total : !cancelled);
        if (reachedEnd)
        {
            Complete(job, length);
            return;
        }

        if (job.State == DownloadState.Downloading)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Pause);
        }
        else if (job.State == DownloadState.Resolving)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Pause);
        }

        Save(job, SegmentsFor(job));
        _viewModel.ShowJobUpdate(job);
    }

    private void Complete(DownloadJob job, long length)
    {
        if (length <= 0)
        {
            Fail(job);
            return;
        }

        job.TotalBytes = job.TotalBytes > 0 ? job.TotalBytes : length;
        if (length < job.TotalBytes)
        {
            job.TotalBytes = length;
        }

        job.ReceivedBytes = length;
        if (job.State == DownloadState.Resolving)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Resolved);
        }
        else if (job.State == DownloadState.Paused)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Resume);
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Resolved);
        }

        if (job.State != DownloadState.Downloading)
        {
            Save(job, SegmentsFor(job));
            _viewModel.ShowJobUpdate(job);
            return;
        }

        var end = job.TotalBytes - 1;
        var segment = new Segment(job.Id, 0, end, length, SegmentState.Complete);
        var moved = _finalizer.Finalize(job, [segment]);
        if (moved is null)
        {
            Fail(job);
            return;
        }

        job.FinalPath = moved;
        job.ReceivedBytes = length;
        _viewModel.ShowJobUpdate(job);
    }

    private void Fail(DownloadJob job)
    {
        if (job.State == DownloadState.Resolving)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Fail);
        }
        else if (job.State == DownloadState.Downloading)
        {
            job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Fail);
        }

        Save(job, SegmentsFor(job));
        _viewModel.ShowJobUpdate(job);
    }

    private async Task FinishQuietlyAsync(DownloadJob job, CancellationTokenSource cts, long length, bool paused)
    {
        try
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (IsCurrent(job.Id, cts))
                {
                    Finish(job, length, job.TotalBytes > 0 ? job.TotalBytes : null, paused);
                }
            }).Task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The window is closing. The partial file stays where the last flush left it.
        }
    }

    private async Task<long?> ProbeLengthAsync(Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = await _probe
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                return response.Content.Headers.ContentRange?.Length;
            }

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return response.Content.Headers.ContentLength;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException)
        {
        }

        return null;
    }

    private void Save(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        if (_repository.GetById(job.Id) is null)
        {
            return;
        }

        _repository.Update(job, segments);
    }

    private static List<Segment> SegmentsFor(DownloadJob job)
    {
        if (job.TotalBytes <= 0)
        {
            return [];
        }

        var received = Math.Clamp(job.ReceivedBytes, 0, job.TotalBytes);
        var state = received >= job.TotalBytes ? SegmentState.Complete : SegmentState.Active;
        return [new Segment(job.Id, 0, job.TotalBytes - 1, received, state)];
    }

    private bool IsCurrent(Guid id, CancellationTokenSource cts)
    {
        lock (_gate)
        {
            return _runs.TryGetValue(id, out var current) && ReferenceEquals(current, cts);
        }
    }

    private void Cancel(Guid id)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (!_runs.TryGetValue(id, out cts))
            {
                return;
            }
        }

        cts.Cancel();
    }

    private void Forget(Guid id, CancellationTokenSource cts)
    {
        lock (_gate)
        {
            if (_runs.TryGetValue(id, out var current) && ReferenceEquals(current, cts))
            {
                _runs.Remove(id);
            }
        }
    }

    private static long ExistingLength(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return 0;
        }

        return new FileInfo(path).Length;
    }

    private static void EnsureFolder(string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }
    }

    private sealed class SilentLogger : IDownloadEventLogger
    {
        public void LogError(string message, Exception error)
        {
        }
    }

    private sealed class DispatcherProgress : IProgress<DownloadProgress>
    {
        private readonly Action<DownloadProgress> _apply;
        private readonly Dispatcher _dispatcher;

        public DispatcherProgress(Action<DownloadProgress> apply, Dispatcher dispatcher)
        {
            _apply = apply;
            _dispatcher = dispatcher;
        }

        public void Report(DownloadProgress value)
        {
            if (_dispatcher.CheckAccess())
            {
                _apply(value);
                return;
            }

            _ = _dispatcher.InvokeAsync(() => _apply(value));
        }
    }
}
