// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>A database (IndexedDB §2.1): a name, a version and object stores.
/// It also tracks the connections and transactions that use it.</summary>
public sealed class IndexedDatabase(string name)
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>Zero until the first upgrade transaction commits.</summary>
    public ulong Version { get; internal set; }

    internal List<IdbObjectStore> Stores { get; set; } = [];

    internal List<IdbConnection> Connections { get; } = [];

    internal IdbTransaction? UpgradeTransaction { get; set; }

    // Unfinished transactions, oldest first.
    internal List<IdbTransaction> LiveTransactions { get; } = [];

    internal IdbObjectStore? FindStore(string storeName) => Stores.Find(s => s.Name == storeName);

    /// <summary>IndexedDB §2.7.2: starts each waiting transaction whose scope no
    /// older unfinished transaction blocks.</summary>
    internal void StartTransactions()
    {
        for (var i = 0; i < LiveTransactions.Count; i++)
        {
            var candidate = LiveTransactions[i];
            if (candidate.Started)
            {
                continue;
            }

            var blocked = false;
            for (var j = 0; j < i && !blocked; j++)
            {
                var older = LiveTransactions[j];
                blocked = (candidate.Mode != IDBTransactionMode.Readonly || older.Mode != IDBTransactionMode.Readonly)
                    && older.Overlaps(candidate);
            }

            if (!blocked)
            {
                candidate.Start();
            }
        }
    }
}

internal readonly record struct StoreRecord(IdbKey Key, SerializedValue Value);

internal readonly record struct IndexRecord(IdbKey Key, IdbKey PrimaryKey);

/// <summary>An object store (IndexedDB §2.2). Records stay sorted by key.</summary>
public sealed class IdbObjectStore
{
    private const double MaxGeneratedKey = 9007199254740992;

    internal IdbObjectStore(string name, IdbKeyPath? keyPath, bool autoIncrement)
    {
        Name = name;
        KeyPath = keyPath;
        GeneratorCurrent = autoIncrement ? 1 : null;
    }

    public string Name { get; internal set; }

    /// <summary>Null for a store with out-of-line keys.</summary>
    public IdbKeyPath? KeyPath { get; }

    public bool AutoIncrement => GeneratorCurrent is not null;

    // IndexedDB §2.11 key generator current number, or null without a generator.
    internal double? GeneratorCurrent { get; private set; }

    internal bool Deleted { get; set; }

    internal List<StoreRecord> Records { get; private set; } = [];

    internal List<IdbIndex> Indexes { get; set; } = [];

    internal IdbIndex? FindIndex(string indexName) => Indexes.Find(i => i.Name == indexName);

    internal int Find(IdbKey key) => Search.Find(Records.Count, i => Records[i].Key.CompareTo(key));

    internal SerializedValue? ValueOf(IdbKey key)
    {
        var at = Find(key);
        return at >= 0 ? Records[at].Value : null;
    }

    /// <summary>Indices of the records in <paramref name="range"/>: [start, end).</summary>
    internal (int Start, int End) Span(IdbKeyRange range) =>
        Search.Span(Records.Count, i => Records[i].Key, range);

    /// <summary>IndexedDB §6.1 "store a record into an object store". Throws a
    /// <c>ConstraintError</c> and changes nothing when a constraint fails.</summary>
    internal IdbKey Put(SerializedValue value, IdbKey? key, bool noOverwrite)
    {
        var generator = GeneratorCurrent;
        if (generator is { } current)
        {
            if (key is null)
            {
                if (current > MaxGeneratedKey)
                {
                    throw DomException.Create("ConstraintError", "The key generator is exhausted.");
                }

                key = new IdbKey.Number(current);
                generator = current + 1;
                if (KeyPath is IdbKeyPath.Single single)
                {
                    IdbKeyPath.Inject(value, key, single.Path);
                }
            }
            else if (key is IdbKey.Number number)
            {
                var floor = Math.Floor(Math.Min(number.Value, MaxGeneratedKey));
                if (floor >= current)
                {
                    generator = floor + 1;
                }
            }
        }

        if (key is null)
        {
            throw new InvalidOperationException("A store without a key generator needs a key.");
        }

        var existing = Find(key);
        if (noOverwrite && existing >= 0)
        {
            throw DomException.Create("ConstraintError", "A record with this key already exists.");
        }

        var indexKeys = new List<IdbKey>[Indexes.Count];
        for (var i = 0; i < Indexes.Count; i++)
        {
            indexKeys[i] = Indexes[i].KeysFor(value);
            if (Indexes[i].Unique && Indexes[i].Conflicts(indexKeys[i], key))
            {
                throw DomException.Create("ConstraintError", $"The index '{Indexes[i].Name}' requires unique keys.");
            }
        }

        if (existing >= 0)
        {
            RemoveFromIndexes(key);
            Records[existing] = new StoreRecord(key, value);
        }
        else
        {
            Records.Insert(~existing, new StoreRecord(key, value));
        }

        for (var i = 0; i < Indexes.Count; i++)
        {
            foreach (var indexKey in indexKeys[i])
            {
                Indexes[i].Insert(new IndexRecord(indexKey, key));
            }
        }

        GeneratorCurrent = generator;
        return key;
    }

    /// <summary>IndexedDB §6.4 "delete records from an object store".</summary>
    internal void Delete(IdbKeyRange range)
    {
        var (start, end) = Span(range);
        if (start >= end)
        {
            return;
        }

        Records.RemoveRange(start, end - start);
        foreach (var index in Indexes)
        {
            index.Records.RemoveAll(r => range.Includes(r.PrimaryKey));
        }
    }

    /// <summary>IndexedDB §6.6 "clear an object store". The key generator keeps its number.</summary>
    internal void Clear()
    {
        Records.Clear();
        foreach (var index in Indexes)
        {
            index.Records.Clear();
        }
    }

    private void RemoveFromIndexes(IdbKey primaryKey)
    {
        foreach (var index in Indexes)
        {
            index.Records.RemoveAll(r => r.PrimaryKey.Equals(primaryKey));
        }
    }

    internal StoreSnapshot Snapshot() => new(this, [.. Records], GeneratorCurrent,
        Indexes.Select(i => (i, i.Records.ToList())).ToList());

    internal sealed class StoreSnapshot(IdbObjectStore store, List<StoreRecord> records, double? generator, List<(IdbIndex Index, List<IndexRecord> Records)> indexes)
    {
        public void Restore()
        {
            store.Records = records;
            store.GeneratorCurrent = generator;
            foreach (var (index, indexRecords) in indexes)
            {
                index.Records = indexRecords;
            }
        }
    }
}

/// <summary>An index (IndexedDB §2.6). Records sort by key, then by primary key.</summary>
public sealed class IdbIndex
{
    internal IdbIndex(IdbObjectStore store, string name, IdbKeyPath keyPath, bool unique, bool multiEntry)
    {
        Store = store;
        Name = name;
        KeyPath = keyPath;
        Unique = unique;
        MultiEntry = multiEntry;
    }

    internal IdbObjectStore Store { get; }

    public string Name { get; internal set; }

    public IdbKeyPath KeyPath { get; }

    public bool Unique { get; }

    public bool MultiEntry { get; }

    internal bool Deleted { get; set; }

    internal List<IndexRecord> Records { get; set; } = [];

    internal (int Start, int End) Span(IdbKeyRange range) =>
        Search.Span(Records.Count, i => Records[i].Key, range);

    /// <summary>The index keys of a stored value; empty when the key path does not
    /// yield a valid key.</summary>
    internal List<IdbKey> KeysFor(SerializedValue value)
    {
        if (KeyPath.Extract(value, MultiEntry) is not IdbExtraction.Found found)
        {
            return [];
        }

        return MultiEntry && found.Key is IdbKey.Array array ? [.. array.Subkeys] : [found.Key];
    }

    internal bool Conflicts(List<IdbKey> keys, IdbKey primaryKey)
    {
        foreach (var key in keys)
        {
            var (start, end) = Span(IdbKeyRange.Only(key));
            for (var i = start; i < end; i++)
            {
                if (!Records[i].PrimaryKey.Equals(primaryKey))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal void Insert(IndexRecord record)
    {
        var at = Search.Find(Records.Count, i => Compare(Records[i], record.Key, record.PrimaryKey));
        if (at < 0)
        {
            Records.Insert(~at, record);
        }
    }

    internal static int Compare(IndexRecord record, IdbKey key, IdbKey primaryKey)
    {
        var c = record.Key.CompareTo(key);
        return c != 0 ? c : record.PrimaryKey.CompareTo(primaryKey);
    }

    /// <summary>Fills a new index from the records of its store. Throws a
    /// <c>ConstraintError</c> when a unique index meets a duplicate key.</summary>
    internal void Populate()
    {
        foreach (var record in Store.Records)
        {
            var keys = KeysFor(record.Value);
            if (Unique && Conflicts(keys, record.Key))
            {
                throw DomException.Create("ConstraintError", $"The index '{Name}' requires unique keys.");
            }

            foreach (var key in keys)
            {
                Insert(new IndexRecord(key, record.Key));
            }
        }
    }
}

internal static class Search
{
    /// <summary>Binary search over sorted positions. Returns the position whose
    /// comparison is zero, or the complement of the insertion point.</summary>
    public static int Find(int count, Func<int, int> compareAt)
    {
        int low = 0, high = count - 1;
        while (low <= high)
        {
            var mid = low + ((high - low) >> 1);
            var c = compareAt(mid);
            if (c == 0)
            {
                return mid;
            }

            if (c < 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return ~low;
    }

    /// <summary>The first position where <paramref name="holds"/> is true, for a
    /// predicate that is false and then true across the positions.</summary>
    public static int First(int count, Func<int, bool> holds)
    {
        int low = 0, high = count;
        while (low < high)
        {
            var mid = low + ((high - low) >> 1);
            if (holds(mid))
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        return low;
    }

    public static (int Start, int End) Span(int count, Func<int, IdbKey> keyAt, IdbKeyRange range)
    {
        var start = range.LowerBound is null ? 0 : First(count, i => !range.IsBelow(keyAt(i)));
        var end = range.UpperBound is null ? count : First(count, i => range.IsAbove(keyAt(i)));
        return (start, Math.Max(start, end));
    }
}
