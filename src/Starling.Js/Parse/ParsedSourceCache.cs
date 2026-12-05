// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Ast;

namespace Starling.Js.Parse;

/// <summary>
/// Keeps the syntax trees of recently loaded scripts and modules, so that
/// loading the same source text again does not parse it again.
/// </summary>
/// <remarks>
/// <para>The key is the whole source text and the goal it is parsed under. A
/// syntax tree depends on nothing else: it holds no source name, no realm
/// object and no state of a load. The parser is the only writer of a tree, so
/// any number of realms and threads may compile from one tree at once.</para>
/// <para>Only the tree is shared. Each load compiles its own bytecode, because
/// a <see cref="Bytecode.Chunk"/> holds inline caches and function templates
/// that belong to one realm.</para>
/// <para>The cache holds at most a fixed number of source characters. When a
/// new tree does not fit, the trees unused for longest leave first. A source
/// that fails to parse is not kept.</para>
/// </remarks>
public sealed class ParsedSourceCache
{
    /// <summary>A shorter source parses about as fast as it is looked up.</summary>
    private const int MinCachedLength = 1024;

    private const int SharedCapacity = 1024 * 1024;

    private enum Goal
    {
        Unset = 0,
        Script,
        Module,
    }

    private readonly record struct Key(Goal Goal, string Source);

    private sealed record Entry(Key Key, Program Program);

    private readonly Lock _gate = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = [];

    /// <summary>Most recently used first.</summary>
    private readonly LinkedList<Entry> _byUse = new();

    private readonly int _capacity;
    private int _heldCharacters;

    /// <summary>The cache that page sessions load through. One process has one.</summary>
    public static ParsedSourceCache Shared { get; } = new(SharedCapacity);

    /// <summary>Creates an empty cache.</summary>
    /// <param name="capacityInCharacters">The most source characters whose
    /// trees the cache holds at once. A longer source is parsed and not kept.</param>
    public ParsedSourceCache(int capacityInCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacityInCharacters);
        _capacity = capacityInCharacters;
    }

    /// <summary>The syntax tree of <paramref name="source"/> as a classic
    /// script. Callers must not change the tree.</summary>
    /// <exception cref="JsParseException">The source is not a valid script.</exception>
    public Program ParseScript(string source) => Parse(new Key(Goal.Script, source));

    /// <summary>The syntax tree of <paramref name="source"/> as a module.
    /// Callers must not change the tree.</summary>
    /// <exception cref="JsParseException">The source is not a valid module.</exception>
    public Program ParseModule(string source) => Parse(new Key(Goal.Module, source));

    private Program Parse(Key key)
    {
        ArgumentNullException.ThrowIfNull(key.Source);
        var length = key.Source.Length;
        if (length < MinCachedLength || length > _capacity)
        {
            return ParseNow(key);
        }

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var held))
            {
                _byUse.Remove(held);
                _byUse.AddFirst(held);
                return held.Value.Program;
            }
        }

        // Parsed outside the lock. Two threads that load one new source at
        // the same time both parse it, and the first to finish is kept.
        var program = ParseNow(key);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var raced))
            {
                return raced.Value.Program;
            }

            while (_heldCharacters + length > _capacity)
            {
                var oldest = _byUse.Last!;
                _byUse.RemoveLast();
                _entries.Remove(oldest.Value.Key);
                _heldCharacters -= oldest.Value.Key.Source.Length;
            }

            _entries.Add(key, _byUse.AddFirst(new Entry(key, program)));
            _heldCharacters += length;
        }

        return program;
    }

    private static Program ParseNow(Key key)
    {
        var parser = new JsParser(key.Source);
        return key.Goal switch
        {
            Goal.Script => parser.ParseProgram(),
            Goal.Module => parser.ParseModule(),
            _ => throw new InvalidOperationException("The source has no goal."),
        };
    }
}
