// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

public enum LockMode
{
    Shared = 0,
    Exclusive = 1,
}

/// <summary>A lock granted to one request. Its name and mode never change.</summary>
public sealed class HeldLock
{
    internal HeldLock(LockRequest request)
    {
        Request = request;
    }

    internal LockRequest Request { get; }

    public string Name => Request.Name;

    public LockMode Mode => Request.Mode;
}

/// <summary>One call to <c>LockManager.request</c>, from the moment it is queued
/// until its lock is released, stolen or the request is aborted.</summary>
public sealed class LockRequest
{
    /// <summary>Creates a request that is not yet queued.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="mode">The requested mode.</param>
    /// <param name="clientId">The client that made the request.</param>
    /// <param name="granted">Runs once, under the registry's lock, when the
    /// request becomes a held lock. It must only queue work.</param>
    /// <param name="stolen">Runs under the registry's lock when another request
    /// steals the held lock. It must only queue work.</param>
    public LockRequest(string name, LockMode mode, string clientId, Action<HeldLock> granted, Action stolen)
    {
        Name = name;
        Mode = mode;
        ClientId = clientId;
        Granted = granted;
        Stolen = stolen;
    }

    public string Name { get; }
    public LockMode Mode { get; }
    public string ClientId { get; }
    internal Action<HeldLock> Granted { get; }
    internal Action Stolen { get; }
}

/// <summary>A held lock or pending request as <c>LockManager.query</c> reports it.</summary>
public sealed record LockInfo(string Name, LockMode Mode, string ClientId);

/// <summary>The held locks and pending requests of one origin.</summary>
public sealed record LockSnapshot(IReadOnlyList<LockInfo> Held, IReadOnlyList<LockInfo> Pending);

public enum LockRequestOutcome
{
    Unknown = 0,
    Queued,
    NotAvailable,
}

/// <summary>The lock managers of every origin on one host. Windows on different
/// threads share it, so every operation takes one lock.</summary>
public sealed class LockRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<StorageKey, OriginLocks> _origins = [];

    /// <summary>Web Locks "request a lock". <paramref name="steal"/> and
    /// <paramref name="ifAvailable"/> must not both be true.</summary>
    public LockRequestOutcome Request(StorageKey origin, LockRequest request, bool steal, bool ifAvailable)
    {
        lock (_gate)
        {
            var locks = Origin(origin);
            var queue = locks.Queue(request.Name);
            if (steal)
            {
                for (var i = locks.Held.Count - 1; i >= 0; i--)
                {
                    var held = locks.Held[i];
                    if (held.Name == request.Name)
                    {
                        locks.Held.RemoveAt(i);
                        held.Request.Stolen();
                    }
                }

                queue.AddFirst(request);
            }
            else if (ifAvailable && !(queue.Count == 0 && Compatible(locks, request)))
            {
                if (queue.Count == 0)
                {
                    locks.Queues.Remove(request.Name);
                }

                Prune(origin, locks);
                return LockRequestOutcome.NotAvailable;
            }
            else
            {
                queue.AddLast(request);
            }

            Process(locks, request.Name);
            return LockRequestOutcome.Queued;
        }
    }

    /// <summary>Web Locks "release the lock". Does nothing for a lock that was stolen.</summary>
    public void Release(StorageKey origin, HeldLock held)
    {
        lock (_gate)
        {
            if (_origins.TryGetValue(origin, out var locks) && locks.Held.Remove(held))
            {
                Process(locks, held.Name);
                Prune(origin, locks);
            }
        }
    }

    /// <summary>Web Locks "abort the request". Returns false when the request is no longer pending.</summary>
    public bool Abort(StorageKey origin, LockRequest request)
    {
        lock (_gate)
        {
            if (!_origins.TryGetValue(origin, out var locks) || !locks.Queues.TryGetValue(request.Name, out var queue) || !queue.Remove(request))
            {
                return false;
            }

            Process(locks, request.Name);
            Prune(origin, locks);
            return true;
        }
    }

    /// <summary>Releases the held locks and drops the pending requests of a client that has gone away.</summary>
    public void ReleaseClient(StorageKey origin, string clientId)
    {
        lock (_gate)
        {
            if (!_origins.TryGetValue(origin, out var locks))
            {
                return;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            locks.Held.RemoveAll(held =>
            {
                if (held.Request.ClientId != clientId)
                {
                    return false;
                }

                names.Add(held.Name);
                return true;
            });
            foreach (var (name, queue) in locks.Queues.ToArray())
            {
                for (var node = queue.First; node is not null;)
                {
                    var next = node.Next;
                    if (node.Value.ClientId == clientId)
                    {
                        queue.Remove(node);
                        names.Add(name);
                    }

                    node = next;
                }
            }

            foreach (var name in names)
            {
                Process(locks, name);
            }

            Prune(origin, locks);
        }
    }

    public LockSnapshot Snapshot(StorageKey origin)
    {
        lock (_gate)
        {
            if (!_origins.TryGetValue(origin, out var locks))
            {
                return new LockSnapshot([], []);
            }

            var held = locks.Held.Select(static h => new LockInfo(h.Name, h.Mode, h.Request.ClientId)).ToList();
            var pending = locks.Queues.Values.SelectMany(static q => q).Select(static r => new LockInfo(r.Name, r.Mode, r.ClientId)).ToList();
            return new LockSnapshot(held, pending);
        }
    }

    private OriginLocks Origin(StorageKey origin)
    {
        if (!_origins.TryGetValue(origin, out var locks))
        {
            locks = new OriginLocks();
            _origins.Add(origin, locks);
        }

        return locks;
    }

    // A closed client must leave no state behind for its origin.
    private void Prune(StorageKey origin, OriginLocks locks)
    {
        if (locks.Held.Count == 0 && locks.Queues.Count == 0)
        {
            _origins.Remove(origin);
        }
    }

    private static bool Compatible(OriginLocks locks, LockRequest request) =>
        request.Mode == LockMode.Exclusive
            ? !locks.Held.Exists(h => h.Name == request.Name)
            : !locks.Held.Exists(h => h.Name == request.Name && h.Mode == LockMode.Exclusive);

    // Web Locks "process the lock request queue": grant from the front until a
    // request is not grantable.
    private static void Process(OriginLocks locks, string name)
    {
        if (!locks.Queues.TryGetValue(name, out var queue))
        {
            return;
        }

        while (queue.First is { } first && Compatible(locks, first.Value))
        {
            queue.RemoveFirst();
            var held = new HeldLock(first.Value);
            locks.Held.Add(held);
            first.Value.Granted(held);
        }

        if (queue.Count == 0)
        {
            locks.Queues.Remove(name);
        }
    }

    private sealed class OriginLocks
    {
        public List<HeldLock> Held { get; } = [];

        // Keyed by resource name. Insertion order keeps query() stable.
        public Dictionary<string, LinkedList<LockRequest>> Queues { get; } = new(StringComparer.Ordinal);

        public LinkedList<LockRequest> Queue(string name)
        {
            if (!Queues.TryGetValue(name, out var queue))
            {
                queue = new LinkedList<LockRequest>();
                Queues.Add(name, queue);
            }

            return queue;
        }
    }
}

/// <summary>The lock manager of one window. A window with an opaque origin has
/// no lock manager to obtain, and a closed one belongs to a document that is no
/// longer fully active.</summary>
public sealed class LockManager
{
    private readonly LockRegistry _registry;

    /// <summary>Creates the lock manager of a new window.</summary>
    /// <param name="registry">The host's registry.</param>
    /// <param name="origin">The window's storage key, or null when it has none.</param>
    public LockManager(LockRegistry registry, StorageKey? origin)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Origin = origin;
    }

    /// <summary>The storage key; null when the document has none.</summary>
    public StorageKey? Origin { get; }

    /// <summary>The Web Locks client ID of the window.</summary>
    public string ClientId { get; } = Guid.NewGuid().ToString();

    public bool Closed { get; private set; }

    public LockRequestOutcome Request(LockRequest request, bool steal, bool ifAvailable) =>
        _registry.Request(RequireOrigin(), request, steal, ifAvailable);

    public void Release(HeldLock held) => _registry.Release(RequireOrigin(), held);

    public bool Abort(LockRequest request) => _registry.Abort(RequireOrigin(), request);

    public LockSnapshot Snapshot() => _registry.Snapshot(RequireOrigin());

    private StorageKey RequireOrigin() => Origin ?? throw new InvalidOperationException("An opaque origin has no lock manager.");

    /// <summary>Releases every lock and pending request of the window. Later
    /// requests fail as for a document that is not fully active.</summary>
    public void Close()
    {
        if (Closed)
        {
            return;
        }

        Closed = true;
        if (Origin is { } origin)
        {
            _registry.ReleaseClient(origin, ClientId);
        }
    }
}
