// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Ast;

namespace Starling.Js.Parse;

/// <summary>
/// Keeps the syntax trees of recently loaded scripts and modules within a
/// memory budget, so that loading the same source text again does not parse
/// it again.
/// </summary>
/// <remarks>
/// <para>The key is the source text, found by its hash and confirmed by
/// comparing the text, and the goal it is parsed under. A syntax tree depends
/// on nothing else: it holds no source name, no realm object and no state of a
/// load. The parser is the only writer of a tree, so any number of realms and
/// threads may compile from one tree at once.</para>
/// <para>Only the tree is shared. Each load compiles its own bytecode, because
/// a <see cref="Bytecode.Chunk"/> holds inline caches and function templates
/// that belong to one realm.</para>
/// <para>The parser pre-parses each function body that is not expected to run
/// during the load: the tree keeps a record of the body, and the body is parsed
/// from the source at the function's first call. See
/// <see cref="JsParser.PreParseFunctions"/>.</para>
/// <para>An entry costs the bytes its parse allocated, less those of the
/// function bodies it did not keep, plus the source text. A function body
/// parsed again at a first call is kept in the tree and added to the entry's
/// cost, so a later load of the source parses it neither time; a body that
/// does not fit is parsed again at each load. When the trees held
/// pass the budget, the trees unused for longest leave first. A source that fails to parse is not kept. Threads that ask for a
/// source that is being parsed wait for that parse instead of starting their
/// own.</para>
/// </remarks>
public sealed class ParsedSourceCache
{
    /// <summary>The budget of <see cref="Shared"/> unless the host sets
    /// <see cref="BudgetBytes"/>.</summary>
    public const long DefaultBudgetBytes = 256L * 1024 * 1024;

    /// <summary>A shorter source parses about as fast as it is looked up.</summary>
    private const int MinCachedLength = 1024;

    internal enum Goal
    {
        Unset = 0,
        Script,
        Module,
    }

    /// <summary>The hash is computed once per lookup, so a multi-megabyte
    /// source is hashed once and compared in full only on a hash match.</summary>
    internal readonly struct Key(Goal goal, string source) : IEquatable<Key>
    {
        public Goal Goal { get; } = goal;

        public string Source { get; } = source;

        private readonly int _hash = HashCode.Combine(goal, string.GetHashCode(source, StringComparison.Ordinal));

        public bool Equals(Key other) =>
            _hash == other._hash && Goal == other.Goal && string.Equals(Source, other.Source, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is Key other && Equals(other);

        public override int GetHashCode() => _hash;
    }

    /// <summary>A tree being parsed, or a parsed tree in the use list.</summary>
    internal sealed class Entry(Key key)
    {
        public Key Key { get; } = key;

        /// <summary>Completes with the tree, or with null when the parse
        /// failed and each waiter must parse for itself.</summary>
        public TaskCompletionSource<Program?> Parsed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Null while the parse runs and once the entry is evicted.</summary>
        public LinkedListNode<Entry>? Use { get; set; }

        public long Bytes { get; set; }
    }

    /// <summary>Charges the function bodies that a cached tree keeps after
    /// their first call to the entry that holds the tree.</summary>
    internal sealed class BodyBudget
    {
        private readonly ParsedSourceCache _cache;
        private readonly Entry _entry;

        internal BodyBudget(ParsedSourceCache cache, Entry entry)
        {
            _cache = cache;
            _entry = entry;
        }

        /// <summary>Add <paramref name="bytes"/> to the entry, evicting the
        /// trees unused for longest. False when the entry is no longer held or
        /// the bytes do not fit; nothing is charged then.</summary>
        public bool TryCharge(long bytes) => _cache.TryGrow(_entry, bytes);

        /// <summary>Take back bytes that <see cref="TryCharge"/> charged.</summary>
        public void Refund(long bytes) => _cache.Shrink(_entry, bytes);
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<Key, Entry> _entries = [];

    /// <summary>Parsed entries, most recently used first.</summary>
    private readonly LinkedList<Entry> _byUse = new();

    private long _heldBytes;
    private long _budgetBytes;

    /// <summary>The one cache of the process. Every engine, page, frame and
    /// worker parses through it.</summary>
    public static ParsedSourceCache Shared { get; } = new(DefaultBudgetBytes);

    /// <summary>Creates an empty cache.</summary>
    /// <param name="budgetBytes">The most bytes of trees and source text the
    /// cache holds at once. A source whose entry alone passes the budget is
    /// parsed and not kept.</param>
    public ParsedSourceCache(long budgetBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        _budgetBytes = budgetBytes;
    }

    /// <summary>The most bytes of trees and source text the cache holds.
    /// Lowering it drops the trees unused for longest until the rest fit.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long BudgetBytes
    {
        get => Volatile.Read(ref _budgetBytes);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            lock (_gate)
            {
                _budgetBytes = value;
                EvictUntilFits(0);
            }
        }
    }

    /// <summary>The bytes of trees and source text the cache holds now. Never
    /// more than <see cref="BudgetBytes"/>.</summary>
    public long HeldBytes
    {
        get
        {
            lock (_gate)
            {
                return _heldBytes;
            }
        }
    }

    /// <summary>The syntax tree of <paramref name="source"/> as a classic
    /// script. Callers must not change the tree.</summary>
    /// <exception cref="JsParseException">The source is not a valid script.</exception>
    public Program ParseScript(string source) => Parse(Goal.Script, source);

    /// <summary>The syntax tree of <paramref name="source"/> as a module.
    /// Callers must not change the tree.</summary>
    /// <exception cref="JsParseException">The source is not a valid module.</exception>
    public Program ParseModule(string source) => Parse(Goal.Module, source);

    private Program Parse(Goal goal, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length < MinCachedLength || SourceBytes(source) > BudgetBytes)
        {
            return ParseNow(goal, source, budget: null).Program;
        }

        var key = new Key(goal, source);
        Entry? inFlight;
        Entry? started = null;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out inFlight))
            {
                if (inFlight.Use is { } use)
                {
                    _byUse.Remove(use);
                    _byUse.AddFirst(use);
                    return inFlight.Parsed.Task.Result!;
                }
            }
            else
            {
                started = new Entry(key);
                _entries.Add(key, started);
            }
        }

        if (started is not null)
        {
            return ParseAndKeep(started);
        }

        // Another thread is parsing this source. A failure there may come from
        // that thread's stack depth, so this thread parses for itself.
        return inFlight!.Parsed.Task.GetAwaiter().GetResult() ?? ParseNow(goal, source, budget: null).Program;
    }

    private Program ParseAndKeep(Entry entry)
    {
        Program program;
        long allocated;
        try
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            (program, var discarded) = ParseNow(entry.Key.Goal, entry.Key.Source, new BodyBudget(this, entry));
            allocated = GC.GetAllocatedBytesForCurrentThread() - before - discarded;
        }
        catch
        {
            lock (_gate)
            {
                _entries.Remove(entry.Key);
            }

            entry.Parsed.SetResult(null);
            throw;
        }

        lock (_gate)
        {
            entry.Bytes = allocated + SourceBytes(entry.Key.Source);
            if (entry.Bytes > _budgetBytes)
            {
                _entries.Remove(entry.Key);
            }
            else
            {
                EvictUntilFits(entry.Bytes);
                entry.Use = _byUse.AddFirst(entry);
                _heldBytes += entry.Bytes;
            }
        }

        entry.Parsed.SetResult(program);
        return program;
    }

    /// <summary>Drops the trees unused for longest until
    /// <paramref name="incoming"/> more bytes fit. Call it holding the gate.</summary>
    private void EvictUntilFits(long incoming)
    {
        while (_heldBytes + incoming > _budgetBytes && _byUse.Last is { } oldest)
        {
            _byUse.RemoveLast();
            _entries.Remove(oldest.Value.Key);
            _heldBytes -= oldest.Value.Bytes;
            oldest.Value.Use = null;
        }
    }

    private bool TryGrow(Entry entry, long bytes)
    {
        lock (_gate)
        {
            // The entry is moved to the front first, so making room evicts
            // only other entries.
            if (entry.Use is not { } use || entry.Bytes + bytes > _budgetBytes)
            {
                return false;
            }

            _byUse.Remove(use);
            _byUse.AddFirst(use);
            EvictUntilFits(bytes);

            entry.Bytes += bytes;
            _heldBytes += bytes;
            return true;
        }
    }

    private void Shrink(Entry entry, long bytes)
    {
        lock (_gate)
        {
            if (entry.Use is not null)
            {
                entry.Bytes -= bytes;
                _heldBytes -= bytes;
            }
        }
    }

    private static long SourceBytes(string source) => (long)source.Length * sizeof(char);

    /// <summary>The tree, and the bytes the parse allocated for function
    /// bodies it did not keep.</summary>
    private static (Program Program, long DiscardedBytes) ParseNow(Goal goal, string source, BodyBudget? budget)
    {
        // A short source is parsed again at every load, so a pre-parse would
        // make each load parse its called functions twice.
        var parser = new JsParser(source) { PreParseFunctions = source.Length >= MinCachedLength, BodyBudget = budget };
        var program = goal switch
        {
            Goal.Script => parser.ParseProgram(),
            Goal.Module => parser.ParseModule(),
            _ => throw new InvalidOperationException("The source has no goal."),
        };
        return (program, parser.DiscardedBytes);
    }
}
