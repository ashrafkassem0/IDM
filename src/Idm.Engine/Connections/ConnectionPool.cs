using System.Runtime.CompilerServices;

namespace Idm.Engine.Connections;

/// <summary>
/// Hands out live clients for a <see cref="ConnectionKey"/> and takes them back.
/// A worker that finishes a segment keeps the rented client and calls
/// <see cref="UseForNextSegment"/> for the next segment on that same instance.
/// <see cref="Return"/> runs only after those segments, and does not dispose the client.
/// <see cref="Discard"/> closes it after a network error so the next <see cref="Rent"/> creates another.
/// An optional <see cref="HostConnectionLimiter"/> stops a host from holding more live clients than its cap,
/// even when <c>maxPerKey</c> would still allow another client.
/// The factory must not call back into this pool. This type does not open a socket.
/// </summary>
/// <typeparam name="T">The client. Discard and pool disposal call <see cref="IDisposable.Dispose"/>.</typeparam>
public sealed class ConnectionPool<T> : IDisposable
    where T : class, IDisposable
{
    private readonly Func<ConnectionKey, T> _factory;
    private readonly int _maxPerKey;
    private readonly HostConnectionLimiter? _hostLimiter;
    private readonly object _gate = new();
    private readonly Dictionary<ConnectionKey, Slot> _slots = new();
    private bool _disposed;

    /// <summary>
    /// Creates a pool. <paramref name="maxPerKey"/> is the most live clients one key may have,
    /// counting both rented and idle clients.
    /// <paramref name="hostLimiter"/>, when set, also caps live clients for a host across keys.
    /// </summary>
    /// <param name="factory">
    /// Creates a client when <see cref="Rent"/> has no idle client and the key is under the cap.
    /// The delegate is the creation counter: wrap it to see how often a client is constructed.
    /// It must not call this pool.
    /// </param>
    /// <param name="hostLimiter">
    /// Host cap checked before a new client is created.
    /// Reusing an idle client does not open another connection.
    /// Null keeps only <paramref name="maxPerKey"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPerKey"/> is less than 1.</exception>
    public ConnectionPool(
        Func<ConnectionKey, T> factory,
        int maxPerKey,
        HostConnectionLimiter? hostLimiter = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (maxPerKey < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxPerKey),
                maxPerKey,
                "Max clients per key must be at least 1.");
        }

        _factory = factory;
        _maxPerKey = maxPerKey;
        _hostLimiter = hostLimiter;
    }

    /// <summary>
    /// Returns an idle live client for <paramref name="key"/>, or creates one while this key is under the cap.
    /// The caller keeps the instance for the next segment and must not expect a second client for that segment.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> was not produced by <see cref="ConnectionKey"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Every slot for the key is already rented, the host is already at its connection cap,
    /// or the factory returned null.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public T Rent(ConnectionKey key)
    {
        RequireKey(key);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_slots.TryGetValue(key, out var slot))
            {
                EnsureHostCap(key.Host, reusesIdle: false);
                slot = GetOrCreate(key);
            }
            else
            {
                EnsureHostCap(key.Host, slot.HasIdle);
            }

            if (slot.TryTakeIdle(out var idle))
            {
                return idle;
            }

            if (slot.LiveCount >= _maxPerKey)
            {
                throw new InvalidOperationException(
                    $"Every connection for this key is already rented ({_maxPerKey}).");
            }

            var created = _factory(key);
            ArgumentNullException.ThrowIfNull(created);
            slot.AddRented(created);
            return created;
        }
    }

    /// <summary>
    /// Runs the next segment on a client <see cref="Rent"/> already handed out.
    /// The pool does not create a client and does not take the connection back.
    /// Call <see cref="Return"/> only after this, when the worker is finished with the client.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="client"/> or <paramref name="transferSegment"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> was not produced by <see cref="ConnectionKey"/>.</exception>
    /// <exception cref="InvalidOperationException">The client is not rented for <paramref name="key"/>.</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public void UseForNextSegment(ConnectionKey key, T client, Action<T> transferSegment)
    {
        RequireKey(key);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(transferSegment);
        lock (_gate)
        {
            ThrowIfDisposed();
            EnsureRented(key, client);
        }

        transferSegment(client);
    }

    /// <summary>
    /// Puts a rented client back as idle so the next <see cref="Rent"/> can reuse it.
    /// Does not dispose the client.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> was not produced by <see cref="ConnectionKey"/>.</exception>
    /// <exception cref="InvalidOperationException">The client is not rented for <paramref name="key"/>.</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public void Return(ConnectionKey key, T client)
    {
        RequireKey(key);
        ArgumentNullException.ThrowIfNull(client);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_slots.TryGetValue(key, out var slot) || !slot.TryReturn(client))
            {
                throw new InvalidOperationException("The client is not rented for this connection key.");
            }
        }
    }

    /// <summary>
    /// Drops a rented client after a network error and disposes it.
    /// The next <see cref="Rent"/> for the key creates a replacement when the cap allows it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> was not produced by <see cref="ConnectionKey"/>.</exception>
    /// <exception cref="InvalidOperationException">The client is not rented for <paramref name="key"/>.</exception>
    /// <exception cref="ObjectDisposedException">The pool has been disposed.</exception>
    public void Discard(ConnectionKey key, T client)
    {
        RequireKey(key);
        ArgumentNullException.ThrowIfNull(client);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_slots.TryGetValue(key, out var slot) || !slot.TryDetach(client))
            {
                throw new InvalidOperationException("The client is not rented for this connection key.");
            }

            if (slot.LiveCount == 0)
            {
                _slots.Remove(key);
            }
        }

        client.Dispose();
    }

    /// <summary>Disposes every client the pool still tracks, idle or rented.</summary>
    public void Dispose()
    {
        try
        {
            List<T>? clients = null;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                clients = [];
                foreach (var slot in _slots.Values)
                {
                    clients.AddRange(slot.DetachAll());
                }

                _slots.Clear();
            }

            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }
    }

    private void EnsureHostCap(string host, bool reusesIdle)
    {
        if (_hostLimiter is null)
        {
            return;
        }

        var held = LiveCountForHost(host);

        // An idle client handed out again is the same connection, so it does not raise the count.
        if (reusesIdle && held > 0)
        {
            held--;
        }

        if (!_hostLimiter.CanRent(host, held))
        {
            throw new InvalidOperationException(
                $"This host is already at its connection cap ({_hostLimiter.MaxConnectionsFor(host)}).");
        }
    }

    private int LiveCountForHost(string host)
    {
        var count = 0;
        foreach (var (key, slot) in _slots)
        {
            if (string.Equals(key.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                count += slot.LiveCount;
            }
        }

        return count;
    }

    private Slot GetOrCreate(ConnectionKey key)
    {
        if (!_slots.TryGetValue(key, out var slot))
        {
            slot = new Slot();
            _slots.Add(key, slot);
        }

        return slot;
    }

    private void EnsureRented(ConnectionKey key, T client)
    {
        if (!_slots.TryGetValue(key, out var slot) || !slot.IsRented(client))
        {
            throw new InvalidOperationException("The client is not rented for this connection key.");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static void RequireKey(ConnectionKey key)
    {
        if (string.IsNullOrWhiteSpace(key.Scheme)
            || string.IsNullOrWhiteSpace(key.Host)
            || key.Port is < 1 or > 65535)
        {
            throw new ArgumentException(
                "The connection key needs a scheme, a host, and a port from 1 through 65535.",
                nameof(key));
        }
    }

    private sealed class Slot
    {
        private readonly Queue<T> _idle = new();
        private readonly HashSet<T> _rented = new(ReferenceComparer.Instance);

        public int LiveCount => _idle.Count + _rented.Count;

        public bool HasIdle => _idle.Count > 0;

        public bool IsRented(T client) => _rented.Contains(client);

        public bool TryTakeIdle(out T client)
        {
            if (!_idle.TryDequeue(out var idle))
            {
                client = null!;
                return false;
            }

            _rented.Add(idle);
            client = idle;
            return true;
        }

        public void AddRented(T client)
        {
            if (!_rented.Add(client))
            {
                throw new InvalidOperationException("The connection factory returned a client that is already rented.");
            }
        }

        public bool TryReturn(T client)
        {
            if (!_rented.Remove(client))
            {
                return false;
            }

            _idle.Enqueue(client);
            return true;
        }

        public bool TryDetach(T client) => _rented.Remove(client);

        public List<T> DetachAll()
        {
            var clients = new List<T>(_idle.Count + _rented.Count);
            while (_idle.TryDequeue(out var idle))
            {
                clients.Add(idle);
            }

            clients.AddRange(_rented);
            _rented.Clear();
            return clients;
        }
    }

    private sealed class ReferenceComparer : IEqualityComparer<T>
    {
        public static ReferenceComparer Instance { get; } = new();

        private ReferenceComparer()
        {
        }

        public bool Equals(T? left, T? right) => ReferenceEquals(left, right);

        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
