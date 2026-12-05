// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Image;

/// <summary>
/// The decoded pixel memory one page may hold: its image cache, its canvas
/// bitmaps, image bitmaps, patterns and image data, and those of its frames.
/// Pixels that several holders share are charged once, until the last holder
/// lets go. Safe to use from any thread.
/// </summary>
public sealed class PixelBudget
{
    private const long MaxBytesPerForcedCollection = 16L * 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly Dictionary<object, Charge> _charges = new(ReferenceEqualityComparer.Instance);
    private Action<long>[] _reclaimers = [];
    private long _usedBytes;
    private long _grantedSinceCollection = MaxBytesPerForcedCollection;

    /// <summary>A budget of <paramref name="capacityBytes"/>, which must be positive.</summary>
    public PixelBudget(long capacityBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacityBytes);
        CapacityBytes = capacityBytes;
    }

    public long CapacityBytes { get; }

    /// <summary>The bytes that live leases hold now.</summary>
    public long UsedBytes => Interlocked.Read(ref _usedBytes);

    /// <summary>Adds a cache that frees unused pixels when a lease does not fit.
    /// It gets the bytes needed and runs on the thread asking for the lease,
    /// until the returned registration is disposed.</summary>
    public IDisposable AddReclaimer(Action<long> reclaim)
    {
        ArgumentNullException.ThrowIfNull(reclaim);
        lock (_lock)
        {
            _reclaimers = [.. _reclaimers, reclaim];
        }

        return new Reclaimer(this, reclaim);
    }

    /// <summary>
    /// A lease of <paramref name="bytes"/> for <paramref name="pixels"/>, or
    /// null when they do not fit. No scope ends it: it lasts until
    /// <see cref="PixelLease.Release"/> or until the lease is collected.
    /// </summary>
    public PixelLease<T>? TryLease<T>(T pixels, long bytes)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(pixels);
        return TryHold(pixels, bytes) ? new PixelLease<T>(this, scope: null, bytes, pixels, PixelTeardown.Release) : null;
    }

    // Holds pixels another lease already pays for, or charges them.
    internal bool TryHold(object pixels, long bytes)
    {
        lock (_lock)
        {
            if (_charges.TryGetValue(pixels, out var held))
            {
                held.Holders++;
                return true;
            }
        }

        return TryReserve(bytes) && Register(pixels, bytes, reserved: bytes);
    }

    // Records the first holder of pixels whose charge the caller reserved, or
    // one more holder, giving the reservation back, when another lease got
    // there first.
    internal bool Register(object pixels, long bytes, long reserved)
    {
        lock (_lock)
        {
            if (_charges.TryGetValue(pixels, out var held))
            {
                held.Holders++;
                Return(reserved);
                return true;
            }

            _charges.Add(pixels, new Charge(bytes));
            Return(reserved - bytes);
            return true;
        }
    }

    internal void Unhold(object pixels)
    {
        lock (_lock)
        {
            if (_charges.TryGetValue(pixels, out var held) && --held.Holders == 0)
            {
                _charges.Remove(pixels);
                Return(held.Bytes);
            }
        }
    }

    // Takes the charge, first letting caches free unused pixels and then
    // collecting leases that nothing references. Only charges granted since
    // the last collection can have become garbage, and a collection costs
    // time in proportion to the heap, so one runs only after enough was
    // granted: a sixteenth of the budget, at most 16 MiB, or this request
    // when it is larger. A loop of large buffers that script drops then does
    // not fail, and requests that keep failing, such as each draw on a canvas
    // that cannot allocate, do not collect again. Never called with the lock
    // held, since reclaimers and finalizers release leases.
    internal bool TryReserve(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > CapacityBytes)
        {
            return false;
        }

        if (TryAdd(bytes))
        {
            return true;
        }

        foreach (var reclaim in Volatile.Read(ref _reclaimers))
        {
            reclaim(bytes);
            if (TryAdd(bytes))
            {
                return true;
            }
        }

        if (Interlocked.Read(ref _grantedSinceCollection) < Math.Min(MaxBytesPerForcedCollection, Math.Max(bytes, CapacityBytes / 16)))
        {
            return false;
        }

        Interlocked.Exchange(ref _grantedSinceCollection, 0);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return TryAdd(bytes);
    }

    // Negative to charge bytes no reservation took.
    internal void Return(long bytes) => Interlocked.Add(ref _usedBytes, -bytes);

    private bool TryAdd(long bytes)
    {
        var used = Interlocked.Read(ref _usedBytes);
        while (used + bytes <= CapacityBytes)
        {
            var seen = Interlocked.CompareExchange(ref _usedBytes, used + bytes, used);
            if (seen == used)
            {
                Interlocked.Add(ref _grantedSinceCollection, bytes);
                return true;
            }

            used = seen;
        }

        return false;
    }

    private sealed class Charge(long bytes)
    {
        public long Bytes { get; } = bytes;

        public int Holders { get; set; } = 1;
    }

    private sealed class Reclaimer(PixelBudget budget, Action<long> reclaim) : IDisposable
    {
        public void Dispose()
        {
            lock (budget._lock)
            {
                budget._reclaimers = [.. budget._reclaimers.Where(other => other != reclaim)];
            }
        }
    }
}

/// <summary>What ending a <see cref="PixelScope"/> does to a lease.</summary>
public enum PixelTeardown
{
    /// <summary>The lease is released and drops its pixels.</summary>
    Release,

    /// <summary>The parent scope takes the lease, or it is released when
    /// there is no parent. For pixels script memory holds, which cannot vanish
    /// while another realm still reaches them.</summary>
    PassToParent,
}

/// <summary>
/// The leases of one realm. Ending the scope, when the realm's window or
/// frame goes away, releases them and refuses new ones.
/// </summary>
public sealed class PixelScope
{
    private const int MinPruneCount = 64;

    private readonly Lock _lock = new();
    private readonly List<WeakReference<PixelLease>> _leases = [];
    private int _pruneAt = MinPruneCount;
    private bool _ended;

    /// <summary>A scope with no parent.</summary>
    public PixelScope(PixelBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget);
        Budget = budget;
    }

    private PixelScope(PixelScope parent)
    {
        Budget = parent.Budget;
        Parent = parent;
    }

    public PixelBudget Budget { get; }

    /// <summary>The scope that takes <see cref="PixelTeardown.PassToParent"/>
    /// leases when this one ends, or null for a page's own scope.</summary>
    public PixelScope? Parent { get; }

    /// <summary>A scope for a nested realm, which charges the same budget.</summary>
    public PixelScope CreateChild() => new(this);

    /// <summary>A lease of <paramref name="bytes"/> for the new pixels
    /// <paramref name="allocate"/> makes after the charge is taken, or null
    /// when they do not fit or the scope has ended.</summary>
    public PixelLease<T>? TryLease<T>(long bytes, Func<T> allocate, PixelTeardown teardown = PixelTeardown.Release)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(allocate);
        if (IsEnded || !Budget.TryReserve(bytes))
        {
            return null;
        }

        T pixels;
        try
        {
            pixels = allocate();
        }
        catch
        {
            Budget.Return(bytes);
            throw;
        }

        Budget.Register(pixels, bytes, reserved: bytes);
        return Track(new PixelLease<T>(Budget, this, bytes, pixels, teardown));
    }

    /// <summary>A lease of <paramref name="bytes"/> for <paramref name="pixels"/>,
    /// which other holders may share. Pixels another lease already pays for
    /// are not charged again.</summary>
    public PixelLease<T>? TryLease<T>(T pixels, long bytes, PixelTeardown teardown = PixelTeardown.Release)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (IsEnded || !Budget.TryHold(pixels, bytes))
        {
            return null;
        }

        return Track(new PixelLease<T>(Budget, this, bytes, pixels, teardown));
    }

    /// <summary>Releases every lease of this scope, passing those that ask for
    /// it to the parent. Later leases are refused.</summary>
    public void End()
    {
        PixelLease[] live;
        lock (_lock)
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
            live = [.. _leases.Select(static weak => weak.TryGetTarget(out var lease) ? lease : null).OfType<PixelLease>()];
            _leases.Clear();
        }

        foreach (var lease in live)
        {
            if (lease.Teardown == PixelTeardown.PassToParent && Parent?.Track(lease) is not null)
            {
                continue;
            }

            lease.Release();
        }
    }

    private bool IsEnded
    {
        get
        {
            lock (_lock)
            {
                return _ended;
            }
        }
    }

    // Null, after releasing the lease, when the scope ended meanwhile.
    internal TLease? Track<TLease>(TLease lease)
        where TLease : PixelLease
    {
        lock (_lock)
        {
            if (!_ended)
            {
                if (_leases.Count >= _pruneAt)
                {
                    _leases.RemoveAll(static weak => !weak.TryGetTarget(out var held) || held.IsReleased);
                    _pruneAt = Math.Max(MinPruneCount, _leases.Count * 2);
                }

                _leases.Add(new WeakReference<PixelLease>(lease));
                return lease;
            }
        }

        lease.Release();
        return null;
    }
}

/// <summary>
/// One holder's share of a charge against a <see cref="PixelBudget"/>. It
/// ends at <see cref="Release"/>, when its scope ends, or when nothing
/// references the lease any more.
/// </summary>
public abstract class PixelLease
{
    // The pixels the charge is recorded under. Cleared on release, so a lease
    // that script keeps does not keep the pixels.
    private object? _key;
    private PixelBudget? _budget;

    private protected PixelLease(PixelBudget budget, PixelScope? scope, long bytes, object key, PixelTeardown teardown)
    {
        _budget = budget;
        _key = key;
        Scope = scope;
        Bytes = bytes;
        Teardown = teardown;
    }

    ~PixelLease()
    {
        if (Interlocked.Exchange(ref _budget, null) is { } budget && _key is { } key)
        {
            budget.Unhold(key);
        }
    }

    /// <summary>The bytes the pixels take.</summary>
    public long Bytes { get; }

    public bool IsReleased => Volatile.Read(ref _budget) is null;

    internal PixelScope? Scope { get; }

    internal PixelTeardown Teardown { get; }

    /// <summary>Lets go of the pixels, returning their charge when no other
    /// lease holds them. Safe to call more than once.</summary>
    public void Release()
    {
        if (Interlocked.Exchange(ref _budget, null) is { } budget)
        {
            DropPixels();
            if (Interlocked.Exchange(ref _key, null) is { } key)
            {
                budget.Unhold(key);
            }

            GC.SuppressFinalize(this);
        }
    }

    // Ends this lease. The caller lets go of the key, with TakeKey, once the
    // charge it passes on is recorded.
    private protected PixelBudget? Detach()
    {
        var budget = Interlocked.Exchange(ref _budget, null);
        if (budget is not null)
        {
            DropPixels();
            GC.SuppressFinalize(this);
        }

        return budget;
    }

    private protected object? TakeKey() => Interlocked.Exchange(ref _key, null);

    private protected abstract void DropPixels();
}

/// <summary>A <see cref="PixelLease"/> that holds the pixels it pays for.</summary>
public sealed class PixelLease<T> : PixelLease
    where T : class
{
    private T? _pixels;

    internal PixelLease(PixelBudget budget, PixelScope? scope, long bytes, T pixels, PixelTeardown teardown)
        : base(budget, scope, bytes, pixels, teardown)
    {
        _pixels = pixels;
    }

    /// <summary>The pixels, or null once the lease is released.</summary>
    public T? Pixels => Volatile.Read(ref _pixels);

    /// <summary>
    /// Moves this lease's charge to <paramref name="pixels"/> of
    /// <paramref name="bytes"/>, no more than <see cref="PixelLease.Bytes"/>,
    /// and returns the rest. This lease, which must be the only holder of its
    /// pixels, ends. Null when it had already ended.
    /// </summary>
    public PixelLease<TOther>? MoveTo<TOther>(TOther pixels, long bytes, PixelTeardown teardown = PixelTeardown.Release)
        where TOther : class
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, Bytes);
        if (Detach() is not { } budget)
        {
            return null;
        }

        // The new charge is taken without asking for room, and the old one,
        // which is at least as large, is returned after it.
        budget.Register(pixels, bytes, reserved: 0);
        if (TakeKey() is { } key)
        {
            budget.Unhold(key);
        }

        var moved = new PixelLease<TOther>(budget, Scope, bytes, pixels, teardown);
        return Scope is null ? moved : Scope.Track(moved);
    }

    private protected override void DropPixels() => Volatile.Write(ref _pixels, null);
}
