// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>HTML §12.2.1 <c>Storage</c>: one window's view of a shared
/// <see cref="StorageArea"/>. A change made through one view is broadcast to
/// every other view of the same area.</summary>
public sealed class WindowStorage
{
    private readonly Func<string> _documentUrl;
    private readonly Action<StorageChange> _changed;

    /// <summary>Opens a view of <paramref name="area"/>.</summary>
    /// <param name="area">The area the window reads and writes.</param>
    /// <param name="documentUrl">Reads the URL of the window's document, which a change reports.</param>
    /// <param name="changed">Receives a change made through another view of the area.
    /// It runs on the writer's thread and must queue any script work.</param>
    public WindowStorage(StorageArea area, Func<string> documentUrl, Action<StorageChange> changed)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(documentUrl);
        ArgumentNullException.ThrowIfNull(changed);
        Area = area;
        _documentUrl = documentUrl;
        _changed = changed;
        area.Subscribe(this);
    }

    public StorageArea Area { get; }

    public int Count => Area.Count;

    public string? KeyAt(int index) => Area.KeyAt(index);

    public string? GetItem(string key) => Area.GetItem(key);

    public string[] Keys => Area.Keys;

    /// <summary>HTML <c>setItem()</c>. Storing the value a key already has changes nothing.</summary>
    public void Set(string key, string value)
    {
        if (Area.Exchange(key, value) is { Changed: true } result)
        {
            Area.Broadcast(this, new StorageChange(key, result.OldValue, value, _documentUrl()));
        }
    }

    /// <summary>HTML <c>removeItem()</c>. Removing a missing key changes nothing.</summary>
    public void Remove(string key)
    {
        if (Area.Take(key) is { } oldValue)
        {
            Area.Broadcast(this, new StorageChange(key, oldValue, null, _documentUrl()));
        }
    }

    /// <summary>HTML <c>clear()</c>. Clearing an empty area changes nothing.</summary>
    public void Clear()
    {
        if (Area.ClearAll())
        {
            Area.Broadcast(this, new StorageChange(null, null, null, _documentUrl()));
        }
    }

    internal void Notify(StorageChange change) => _changed(change);
}

/// <summary>One change to a storage area. A clear has a null key and values.</summary>
public sealed record StorageChange(string? Key, string? OldValue, string? NewValue, string Url);
