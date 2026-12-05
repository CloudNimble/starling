// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;

namespace Starling.Js.Hosting;

/// <summary>In-memory storage for the origins visited by one host.</summary>
public sealed class WebStorage
{
    private readonly ConcurrentDictionary<StorageKey, StorageArea> _areas = new();

    /// <summary>The storage area that every window with <paramref name="key"/> shares.</summary>
    public StorageArea ForKey(StorageKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _areas.GetOrAdd(key, static _ => new StorageArea());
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
