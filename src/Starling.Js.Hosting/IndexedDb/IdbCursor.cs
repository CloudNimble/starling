// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting.IndexedDb;

public enum IDBCursorDirection
{
    Next,
    Nextunique,
    Prev,
    Prevunique,
}

/// <summary>A cursor (IndexedDB §2.10) over an object store or an index.
/// <see cref="IdbCursorWithValue"/> is a cursor whose value script can read.</summary>
public class IdbCursor
{
    private readonly IdbObjectStore _store;
    private readonly IdbIndex? _index;
    private readonly IdbKeyRange _range;
    private IdbKey? _position;
    private IdbKey? _objectStorePosition;
    private bool _gotValue;
    private IdbRequest? _request;

    private protected IdbCursor(object source, IdbTransaction transaction, IdbObjectStore store, IdbIndex? index, IdbKeyRange range, IDBCursorDirection direction)
    {
        Source = source;
        Transaction = transaction;
        _store = store;
        _index = index;
        _range = range;
        Direction = direction;
    }

    internal static IdbRequest Open(object source, IdbObjectStore store, IdbIndex? index, IdbKeyRange range, IDBCursorDirection direction, bool keyOnly)
    {
        var transaction = source is IdbIndexHandle indexHandle ? indexHandle.Transaction : ((IdbObjectStoreHandle)source).Transaction;
        var cursor = keyOnly
            ? new IdbCursor(source, transaction, store, index, range, direction)
            : new IdbCursorWithValue(source, transaction, store, index, range, direction);
        var request = transaction.Execute(source, () => cursor.Iterate(null, null, 1));
        cursor._request = request;
        return request;
    }

    /// <summary>The <see cref="IdbObjectStoreHandle"/> or <see cref="IdbIndexHandle"/> that opened the cursor.</summary>
    public object Source { get; }

    internal IdbTransaction Transaction { get; }

    public IDBCursorDirection Direction { get; }

    public IdbRequest Request => _request!;

    /// <summary>The key of the current record; null before the first record and after the last.</summary>
    public IdbKey? Key { get; private set; }

    /// <summary>The effective key: the position in an object store, or the
    /// object store position in an index.</summary>
    public IdbKey? PrimaryKey => _index is null ? _position : _objectStorePosition;

    /// <summary>Changes each time the cursor moves, so script wrappers can keep one
    /// script value per position.</summary>
    public int PositionVersion { get; private set; }

    private protected SerializedValue? CurrentValue { get; private set; }

    private bool KeyOnly => this is not IdbCursorWithValue;

    private void RequireUsable()
    {
        Transaction.RequireActive();
        if (_store.Deleted || _index is { Deleted: true })
        {
            throw DomException.Create("InvalidStateError", "The source of the cursor has been deleted.");
        }
    }

    private void RequireGotValue()
    {
        if (!_gotValue)
        {
            throw DomException.Create("InvalidStateError", "The cursor is being iterated or has iterated past its end.");
        }
    }

    /// <summary>IDBCursor.advance(). A count of zero is a <c>TypeError</c> that the caller reports.</summary>
    public void Advance(uint count)
    {
        RequireUsable();
        RequireGotValue();
        Move(() => Iterate(null, null, count));
    }

    /// <summary>IDBCursor.continue(). <paramref name="key"/> is null when script gave no key.</summary>
    public void Continue(Func<IdbKey>? key)
    {
        RequireUsable();
        RequireGotValue();
        var target = key?.Invoke();
        if (target is not null)
        {
            var c = target.CompareTo(_position!);
            if (Direction is IDBCursorDirection.Next or IDBCursorDirection.Nextunique ? c <= 0 : c >= 0)
            {
                throw DomException.Create("DataError", "The key does not lie ahead of the cursor in its direction.");
            }
        }

        Move(() => Iterate(target, null, 1));
    }

    /// <summary>IDBCursor.continuePrimaryKey().</summary>
    public void ContinuePrimaryKey(Func<IdbKey> key, Func<IdbKey> primaryKey)
    {
        RequireUsable();
        if (_index is null)
        {
            throw DomException.Create("InvalidAccessError", "The cursor's source is not an index.");
        }

        if (Direction is not (IDBCursorDirection.Next or IDBCursorDirection.Prev))
        {
            throw DomException.Create("InvalidAccessError", "The cursor's direction is not \"next\" or \"prev\".");
        }

        RequireGotValue();
        var target = key();
        var targetPrimary = primaryKey();
        var c = target.CompareTo(_position!);
        var forward = Direction == IDBCursorDirection.Next;
        if (forward ? c < 0 : c > 0)
        {
            throw DomException.Create("DataError", "The key does not lie ahead of the cursor in its direction.");
        }

        if (c == 0)
        {
            var p = targetPrimary.CompareTo(_objectStorePosition!);
            if (forward ? p <= 0 : p >= 0)
            {
                throw DomException.Create("DataError", "The primary key does not lie ahead of the cursor in its direction.");
            }
        }

        Move(() => Iterate(target, targetPrimary, 1));
    }

    private void Move(Func<IdbResult> operation)
    {
        _gotValue = false;
        Request.Reset();
        Transaction.Enqueue(Request, operation);
    }

    /// <summary>IDBCursor.update(): stores a new value at the effective key.</summary>
    public IdbRequest Update(Func<SerializedValue> value)
    {
        RequireUsable();
        Transaction.RequireWritable();
        RequireGotValue();
        if (KeyOnly)
        {
            throw DomException.Create("InvalidStateError", "A key cursor has no value to update.");
        }

        var effectiveKey = PrimaryKey!;
        var clone = Transaction.Clone(value);
        if (_store.KeyPath is { } keyPath
            && (keyPath.Extract(clone) is not IdbExtraction.Found found || !found.Key.Equals(effectiveKey)))
        {
            throw DomException.Create("DataError", "The value's in-line key differs from the cursor's key.");
        }

        return Transaction.Execute(this, () =>
        {
            Transaction.WillModify(_store);
            return new IdbResult.Key(_store.Put(clone, effectiveKey, noOverwrite: false));
        });
    }

    /// <summary>IDBCursor.delete(): deletes the record at the effective key.</summary>
    public IdbRequest Delete()
    {
        RequireUsable();
        Transaction.RequireWritable();
        RequireGotValue();
        if (KeyOnly)
        {
            throw DomException.Create("InvalidStateError", "A key cursor cannot delete.");
        }

        var effectiveKey = PrimaryKey!;
        return Transaction.Execute(this, () =>
        {
            Transaction.WillModify(_store);
            _store.Delete(IdbKeyRange.Only(effectiveKey));
            return IdbResult.Undefined.Instance;
        });
    }

    // IndexedDB §6.7 "iterate a cursor".
    private IdbResult Iterate(IdbKey? key, IdbKey? primaryKey, uint count)
    {
        var position = _position;
        var objectStorePosition = _objectStorePosition;
        var found = -1;
        for (; count > 0; count--)
        {
            found = Direction switch
            {
                IDBCursorDirection.Next => FindNext(key, primaryKey, position, objectStorePosition, unique: false),
                IDBCursorDirection.Nextunique => FindNext(key, null, position, null, unique: true),
                IDBCursorDirection.Prev => FindPrev(key, primaryKey, position, objectStorePosition),
                _ => FindPrevUnique(key, position),
            };
            if (found < 0)
            {
                Key = null;
                if (_index is not null)
                {
                    _objectStorePosition = null;
                }

                CurrentValue = null;
                PositionVersion++;
                return IdbResult.Null.Instance;
            }

            position = KeyAt(found);
            objectStorePosition = _index is null ? null : PrimaryAt(found);
        }

        _position = position;
        _objectStorePosition = objectStorePosition;
        Key = position;
        if (!KeyOnly)
        {
            CurrentValue = _index is null ? _store.Records[found].Value : _store.ValueOf(PrimaryAt(found)!);
        }

        _gotValue = true;
        PositionVersion++;
        return new IdbResult.Cursor(this);
    }

    private int Count => _index is null ? _store.Records.Count : _index.Records.Count;

    private IdbKey KeyAt(int i) => _index is null ? _store.Records[i].Key : _index.Records[i].Key;

    private IdbKey PrimaryAt(int i) => _index is null ? _store.Records[i].Key : _index.Records[i].PrimaryKey;

    private int CompareAt(int i, IdbKey key, IdbKey? primaryKey)
    {
        var c = KeyAt(i).CompareTo(key);
        return c != 0 || primaryKey is null ? c : PrimaryAt(i).CompareTo(primaryKey);
    }

    // The first record that satisfies every lower-bound condition is the
    // largest of the first positions that satisfy each one.
    private int FindNext(IdbKey? key, IdbKey? primaryKey, IdbKey? position, IdbKey? objectStorePosition, bool unique)
    {
        var count = Count;
        var start = 0;
        if (key is not null)
        {
            start = Math.Max(start, Search.First(count, i => CompareAt(i, key, primaryKey) >= 0));
        }

        if (position is not null)
        {
            var byPrimary = !unique && _index is not null ? objectStorePosition : null;
            start = Math.Max(start, Search.First(count, i => CompareAt(i, position, byPrimary) > 0));
        }

        if (_range.LowerBound is not null)
        {
            start = Math.Max(start, Search.First(count, i => !_range.IsBelow(KeyAt(i))));
        }

        return start < count && !_range.IsAbove(KeyAt(start)) ? start : -1;
    }

    private int FindPrev(IdbKey? key, IdbKey? primaryKey, IdbKey? position, IdbKey? objectStorePosition)
    {
        var last = LastAtOrBelow(key, primaryKey, position, _index is null ? null : objectStorePosition);
        return last >= 0 && !_range.IsBelow(KeyAt(last)) ? last : -1;
    }

    // "prevunique" visits the records that "nextunique" visits, in reverse order.
    private int FindPrevUnique(IdbKey? key, IdbKey? position)
    {
        var last = LastAtOrBelow(key, null, position, null);
        if (last < 0 || _range.IsBelow(KeyAt(last)))
        {
            return -1;
        }

        var lastKey = KeyAt(last);
        return Search.First(Count, i => KeyAt(i).CompareTo(lastKey) >= 0);
    }

    // The last record at or below key, below position, and below the range's upper bound.
    private int LastAtOrBelow(IdbKey? key, IdbKey? primaryKey, IdbKey? position, IdbKey? objectStorePosition)
    {
        var count = Count;
        var end = count;
        if (key is not null)
        {
            end = Math.Min(end, Search.First(count, i => CompareAt(i, key, primaryKey) > 0));
        }

        if (position is not null)
        {
            end = Math.Min(end, Search.First(count, i => CompareAt(i, position, objectStorePosition) >= 0));
        }

        if (_range.UpperBound is not null)
        {
            end = Math.Min(end, Search.First(count, i => _range.IsAbove(KeyAt(i))));
        }

        return end - 1;
    }
}

/// <summary>IDBCursorWithValue: a cursor whose key only flag is false.</summary>
public sealed class IdbCursorWithValue : IdbCursor
{
    internal IdbCursorWithValue(object source, IdbTransaction transaction, IdbObjectStore store, IdbIndex? index, IdbKeyRange range, IDBCursorDirection direction)
        : base(source, transaction, store, index, range, direction)
    {
    }

    /// <summary>The value of the current record; null before the first record and after the last.</summary>
    public SerializedValue? Value => CurrentValue;
}
