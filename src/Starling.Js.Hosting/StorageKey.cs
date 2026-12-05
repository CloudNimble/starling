// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>
/// The key of a document's storage shelf: localStorage, sessionStorage,
/// IndexedDB, Web Locks and the storage manager. A tuple origin is its own
/// key. A <c>file:</c> document has an opaque origin, but browsers give each
/// file its own working storage, so its key is the file's URL without query
/// or fragment. Other opaque origins have no key.
/// </summary>
/// <remarks>Keys compare by value, so a file keeps its storage across reloads.
/// Security decisions never use a key: they compare <see cref="Url.Origin"/>.</remarks>
public sealed class StorageKey : IEquatable<StorageKey>
{
    private readonly string _value;

    private StorageKey(string value) => _value = value;

    /// <summary>The key of a document at <paramref name="url"/> whose origin is
    /// <paramref name="origin"/>. Null when the document has no storage key.</summary>
    public static StorageKey? For(Url.Origin origin, Url.Url url)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(url);
        if (!origin.IsOpaque)
        {
            return new StorageKey(origin.Serialize());
        }

        return url.IsFile ? new StorageKey($"file://{url.Host}{url.Path}") : null;
    }

    /// <summary>A string that names the key, as stores keyed by string use.
    /// A tuple origin's serialization never starts with <c>file:</c>, so the
    /// two kinds of key never collide.</summary>
    public string Serialize() => _value;

    public bool Equals(StorageKey? other) => other is not null && string.Equals(_value, other._value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is StorageKey other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_value);

    public override string ToString() => _value;
}
