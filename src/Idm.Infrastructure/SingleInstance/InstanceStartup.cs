using System.Runtime.ExceptionServices;
using Idm.Application.Ipc;
using Idm.Infrastructure.Ipc;

namespace Idm.Infrastructure.SingleInstance;

/// <summary>
/// Decides whether this process owns the download queues or hands a command to the owner.
/// Returns an exit code for the host to apply. This type never calls <see cref="Environment.Exit"/>.
/// The mutex is held on a dedicated thread because ownership is thread-affine and must outlive awaits.
/// </summary>
public sealed class InstanceStartup : IAsyncDisposable
{
    public static readonly TimeSpan DefaultTimeout = PipeClient.DefaultTimeout;

    private readonly InstanceGuard _guard;
    private readonly PipeServer _server;
    private readonly ManualResetEventSlim _release = new(false);
    private readonly string _pipeName;
    private readonly TimeSpan _timeout;
    private Thread? _ownerThread;
    private volatile bool _acquired;
    private int _guardDisposed;
    private int _decided;
    private int _disposed;

    public InstanceStartup(string? mutexName = null, string? pipeName = null, TimeSpan? timeout = null)
    {
        if (timeout is { } value && value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
        }

        _guard = new InstanceGuard(mutexName);
        _server = new PipeServer(pipeName);
        _pipeName = _server.PipeName;
        _timeout = timeout ?? DefaultTimeout;
    }

    public Task<InstanceDecision> DecideAsync(CancellationToken cancellationToken = default)
    {
        return DecideAsync(actAsClient: false, cancellationToken);
    }

    /// <summary>
    /// When <paramref name="actAsClient"/> is true, this process does not take the mutex.
    /// The client path also runs when the mutex is already held.
    /// </summary>
    public async Task<InstanceDecision> DecideAsync(bool actAsClient, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (Interlocked.Exchange(ref _decided, 1) != 0)
        {
            throw new InvalidOperationException("The instance decision already ran.");
        }

        if (!actAsClient && HoldMutex())
        {
            _ = _server.RunAsync();
            try
            {
                await _server.WaitUntilListeningAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await _server.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return InstanceDecision.Primary;
        }

        return await ContactPrimaryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _server.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            ReleaseMutex();
            _release.Dispose();
        }
    }

    private bool HoldMutex()
    {
        Exception? failure = null;
        using var ready = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                _acquired = _guard.TryAcquire();
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            ready.Set();
            if (!_acquired || failure is not null)
            {
                return;
            }

            _release.Wait();
            DisposeGuard();
        })
        {
            IsBackground = true,
            Name = "IDM single instance",
        };

        _ownerThread = thread;
        thread.Start();
        ready.Wait();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return _acquired;
    }

    private void ReleaseMutex()
    {
        _release.Set();
        var thread = _ownerThread;
        if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
        {
            thread.Join();
        }

        DisposeGuard();
    }

    private void DisposeGuard()
    {
        if (Interlocked.Exchange(ref _guardDisposed, 1) != 0)
        {
            return;
        }

        _guard.Dispose();
    }

    private async Task<InstanceDecision> ContactPrimaryAsync(CancellationToken cancellationToken)
    {
        var client = new PipeClient(_pipeName, _timeout);
        PipeReply reply;
        try
        {
            reply = await client.SendAsync(new Ping(), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return InstanceDecision.HostNotAccepting();
        }
        catch (Exception exception) when (IsHostUnavailable(exception))
        {
            return InstanceDecision.HostNotAccepting();
        }

        if (reply.Ok)
        {
            return InstanceDecision.Delivered;
        }

        if (!reply.Responded)
        {
            return InstanceDecision.HostNotAccepting();
        }

        return InstanceDecision.HostNotAccepting(reply.Error);
    }

    private static bool IsHostUnavailable(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException;
    }
}

/// <summary>
/// Result of the single-instance handshake.
/// A null <see cref="ExitCode"/> means this process is the primary and must keep running.
/// </summary>
public sealed record InstanceDecision
{
    public const string HostNotAcceptingMessage = "النسخة العاملة لا تستقبل الأوامر.";

    private InstanceDecision(int? exitCode, string? message)
    {
        ExitCode = exitCode;
        Message = message;
    }

    public int? ExitCode { get; }

    public string? Message { get; }

    public bool IsPrimary => ExitCode is null;

    public static InstanceDecision Primary { get; } = new(null, null);

    public static InstanceDecision Delivered { get; } = new(0, null);

    public static InstanceDecision HostNotAccepting(string? message = null)
    {
        return new InstanceDecision(
            2,
            string.IsNullOrWhiteSpace(message) ? HostNotAcceptingMessage : message);
    }
}
