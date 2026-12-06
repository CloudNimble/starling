// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>A database's name and version, as <c>databases()</c> reports them.</summary>
public readonly record struct IdbDatabaseInfo(string Name, ulong Version);

/// <summary>IDBFactory (IndexedDB §4.3) for one global.</summary>
public sealed class IdbFactory
{
    private readonly IndexedDbStorage _storage;
    private readonly string? _storageKey;
    private readonly IIndexedDbEventLoop _loop;
    // Under the gate: another global's thread adds the connection when the queue reaches this global's request.
    private readonly List<IdbConnection> _connections = [];

    /// <summary><paramref name="storageKey"/> is null for a global with an opaque
    /// origin; its requests throw a <c>SecurityError</c>.</summary>
    public IdbFactory(IndexedDbStorage storage, string? storageKey, IIndexedDbEventLoop loop)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storageKey = storageKey;
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
    }

    private string StorageKey => _storageKey
        ?? throw DomException.Create("SecurityError", "This origin cannot use Indexed Database.");

    /// <summary>IDBFactory.open(). A null <paramref name="version"/> opens the current
    /// version, or version 1 for a new database. Zero is an <see cref="IndexedDbTypeError"/>.</summary>
    public IdbOpenRequest Open(string name, ulong? version)
    {
        if (version == 0)
        {
            throw new IndexedDbTypeError("The version must be greater than zero.");
        }

        var request = new IdbOpenRequest(_loop);
        _storage.Enqueue(StorageKey, name, new ConnectionQueue.OpenEntry(request, this, version, _connections.Add));
        return request;
    }

    /// <summary>IDBFactory.deleteDatabase().</summary>
    public IdbOpenRequest DeleteDatabase(string name)
    {
        var request = new IdbOpenRequest(_loop);
        _storage.Enqueue(StorageKey, name, new ConnectionQueue.DeleteEntry(request, this));
        return request;
    }

    /// <summary>IDBFactory.databases(): the databases of this storage key that have a version.</summary>
    public IReadOnlyList<IdbDatabaseInfo> Databases()
    {
        var storageKey = StorageKey;
        lock (_storage.Gate)
        {
            return _storage.Store.List(storageKey).Where(d => d.Version != 0).Select(d => new IdbDatabaseInfo(d.Name, d.Version)).ToArray();
        }
    }

    /// <summary>True once the global has gone away. Its requests still in a
    /// connection queue are dropped. Read and written under the storage's gate.</summary>
    internal bool Discarded { get; private set; }

    /// <summary>Closes every connection of this global, as when its document goes away.</summary>
    public void Discard()
    {
        lock (_storage.Gate)
        {
            Discarded = true;
            foreach (var connection in _connections)
            {
                connection.Discard();
            }

            _connections.Clear();
        }
    }
}
