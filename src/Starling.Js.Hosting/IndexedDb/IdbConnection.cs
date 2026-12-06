// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Events;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>A connection to a database (IndexedDB §2.1.1).</summary>
public sealed class IdbConnection : EventTarget
{
    internal IdbConnection(IndexedDatabase database, IIndexedDbEventLoop loop, Lock gate, ulong version, Action<IdbConnection> closed)
    {
        Database = database;
        Loop = loop;
        Gate = gate;
        Version = version;
        StoreSet = [.. database.Stores];
        _closed = closed;
    }

    private readonly Action<IdbConnection> _closed;

    internal IndexedDatabase Database { get; }

    internal IIndexedDbEventLoop Loop { get; }

    /// <summary>The storage's gate, which guards what this connection shares with other globals.</summary>
    internal Lock Gate { get; }

    public string Name => Database.Name;

    public ulong Version { get; internal set; }

    internal List<IdbObjectStore> StoreSet { get; set; }

    internal List<IdbTransaction> Transactions { get; } = [];

    internal bool ClosePending { get; private set; }

    /// <summary>The upgrade transaction of this connection until its abort or complete event.</summary>
    internal IdbTransaction? UpgradeTransaction { get; set; }

    /// <summary>True once the close is pending and every transaction of the connection has finished.</summary>
    internal bool Closed { get; private set; }

    public DomStringList ObjectStoreNames => new(StoreSet.Select(s => s.Name).Order(StringComparer.Ordinal).ToArray());

    /// <summary>IDBDatabase.transaction(). A mode other than "readonly" or
    /// "readwrite" is an <see cref="IndexedDbTypeError"/>.</summary>
    public IdbTransaction Transaction(IReadOnlyList<string> storeNames, IDBTransactionMode mode, IDBTransactionDurability durability)
    {
        if (UpgradeTransaction is not null)
        {
            throw DomException.Create("InvalidStateError", "An upgrade transaction is running on this connection.");
        }

        if (ClosePending)
        {
            throw DomException.Create("InvalidStateError", "The connection is closing.");
        }

        var scope = new List<IdbObjectStore>();
        foreach (var name in storeNames.Distinct(StringComparer.Ordinal))
        {
            scope.Add(StoreSet.Find(s => s.Name == name)
                ?? throw DomException.Create("NotFoundError", $"No object store named '{name}' exists."));
        }

        if (scope.Count == 0)
        {
            throw DomException.Create("InvalidAccessError", "The scope of a transaction cannot be empty.");
        }

        if (mode == IDBTransactionMode.Versionchange)
        {
            throw new IndexedDbTypeError("A transaction's mode must be \"readonly\" or \"readwrite\".");
        }

        return IdbTransaction.Create(this, mode, durability, scope);
    }

    /// <summary>IDBDatabase.close(): the connection closes once its transactions finish.</summary>
    public void Close()
    {
        lock (Gate)
        {
            ClosePending = true;
            CloseIfIdle();
        }
    }

    // Under the gate.
    internal void CloseIfIdle()
    {
        if (!ClosePending || Closed || Transactions.Count > 0)
        {
            return;
        }

        Closed = true;
        Database.Connections.Remove(this);
        _closed(this);
    }

    /// <summary>Closes the connection when its global goes away. Its transactions
    /// abort; no event reaches script.</summary>
    internal void Discard()
    {
        lock (Gate)
        {
            ClosePending = true;
            foreach (var transaction in Transactions.ToArray())
            {
                transaction.Abort(IdbError.Abort());
            }

            CloseIfIdle();
        }
    }

    /// <summary>IDBDatabase.createObjectStore(). <paramref name="keyPath"/>
    /// validates the key path after the transaction checks.</summary>
    public IdbObjectStoreHandle CreateObjectStore(string name, Func<IdbKeyPath?> keyPath, bool autoIncrement)
    {
        var transaction = RequireUpgrade();
        var path = keyPath();
        if (Database.FindStore(name) is not null)
        {
            throw DomException.Create("ConstraintError", $"An object store named '{name}' already exists.");
        }

        if (autoIncrement && path is IdbKeyPath.Sequence or IdbKeyPath.Single { Path: "" })
        {
            throw DomException.Create("InvalidAccessError", "A key generator cannot be used with an empty or sequence key path.");
        }

        var store = new IdbObjectStore(name, path, autoIncrement);
        Database.Stores.Add(store);
        StoreSet.Add(store);
        transaction.StoreCreated(store);
        return transaction.HandleFor(store);
    }

    /// <summary>IDBDatabase.deleteObjectStore().</summary>
    public void DeleteObjectStore(string name)
    {
        var transaction = RequireUpgrade();
        var store = Database.FindStore(name)
            ?? throw DomException.Create("NotFoundError", $"No object store named '{name}' exists.");
        StoreSet.Remove(store);
        Database.Stores.Remove(store);
        transaction.ExistingHandle(store)?.ClearIndexSet();
        store.Deleted = true;
    }

    private IdbTransaction RequireUpgrade()
    {
        var transaction = UpgradeTransaction
            ?? throw DomException.Create("InvalidStateError", "The connection has no upgrade transaction.");
        transaction.RequireActive();
        return transaction;
    }
}
