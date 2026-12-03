namespace Idm.Infrastructure.SingleInstance;

/// <summary>
/// Owns a named mutex so only one process keeps the download queues.
/// </summary>
public sealed class InstanceGuard : IDisposable
{
    public const string DefaultName = @"Local\Idm.SingleInstance";

    private readonly string _name;
    private Mutex? _mutex;
    private bool _ownsMutex;
    private bool _disposed;

    public InstanceGuard(string? name = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            if (name is not null)
            {
                throw new ArgumentException("Mutex name cannot be empty.", nameof(name));
            }

            name = DefaultName;
        }

        _name = name;
    }

    public bool TryAcquire()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_ownsMutex)
        {
            return true;
        }

        Mutex? mutex = new Mutex(initiallyOwned: true, _name, out bool createdNew);
        try
        {
            if (createdNew || TryAcquireExisting(mutex))
            {
                _mutex = mutex;
                _ownsMutex = true;
                mutex = null;
                return true;
            }

            return false;
        }
        finally
        {
            mutex?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            Mutex? mutex = _mutex;
            _mutex = null;

            if (mutex is null)
            {
                return;
            }

            try
            {
                if (_ownsMutex)
                {
                    mutex.ReleaseMutex();
                }
            }
            catch (ApplicationException)
            {
                // The calling thread does not own the mutex.
            }
            finally
            {
                _ownsMutex = false;
                mutex.Dispose();
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }
    }

    private static bool TryAcquireExisting(Mutex mutex)
    {
        try
        {
            if (!mutex.WaitOne(0))
            {
                return false;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous owner exited without releasing. This wait granted ownership.
            return true;
        }

        // This thread already owns the mutex through another guard. WaitOne increased
        // the recursion count, so release that extra count without dropping ownership.
        mutex.ReleaseMutex();
        return false;
    }
}
