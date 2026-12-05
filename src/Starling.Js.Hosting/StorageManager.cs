// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>The Storage Standard view of one window's storage shelf. Starling
/// keeps every bucket in memory for the life of the host, so no bucket is ever
/// persistent and no permission can make one so.</summary>
public sealed class StorageManager
{
    /// <summary>Creates the storage manager of a new window.</summary>
    /// <param name="origin">The window's storage key, or null when it
    /// has no storage shelf.</param>
    public StorageManager(StorageKey? origin)
    {
        Origin = origin;
    }

    /// <summary>The storage key; null when the document has none.</summary>
    public StorageKey? Origin { get; }

    /// <summary>Storage "persisted()": whether the default bucket's mode is persistent.</summary>
    public bool Persisted => false;

    /// <summary>Storage "persist()": the "persistent-storage" permission is
    /// never granted, so the bucket stays best-effort.</summary>
    public bool Persist() => false;
}
