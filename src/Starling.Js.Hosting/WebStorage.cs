// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Starling.Js.Hosting;

/// <summary>In-memory storage for the origins visited by one host.</summary>
public sealed class WebStorage
{
    private readonly ConcurrentDictionary<Url.Origin, StorageArea> _areas = new();
    private readonly ConditionalWeakTable<Url.Origin, StorageArea> _opaqueAreas = [];

    /// <summary>The storage area of <paramref name="origin"/>. A tuple origin
    /// shares its area with every window of the same origin. An opaque origin
    /// gets an area of its own that lives as long as the origin.</summary>
    public StorageArea ForOrigin(Url.Origin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        return origin.IsOpaque
            ? _opaqueAreas.GetValue(origin, static _ => new StorageArea())
            : _areas.GetOrAdd(origin, static _ => new StorageArea());
    }
}

public sealed class StorageArea
{
    private readonly OrderedDictionary<string, string> _items = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _items.Count;
            }
        }
    }

    public bool TryGet(string key, out string value)
    {
        lock (_lock)
        {
            return _items.TryGetValue(key, out value!);
        }
    }

    public string? GetItem(string key) => TryGet(key, out var value) ? value : null;

    public void Set(string key, string value)
    {
        lock (_lock)
        {
            _items[key] = value;
        }
    }

    public bool Remove(string key)
    {
        lock (_lock)
        {
            return _items.Remove(key);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
        }
    }

    public string? KeyAt(int index)
    {
        lock (_lock)
        {
            return (uint)index < (uint)_items.Count ? _items.GetAt(index).Key : null;
        }
    }

    public string[] Keys
    {
        get
        {
            lock (_lock)
            {
                return _items.Keys.ToArray();
            }
        }
    }
}
