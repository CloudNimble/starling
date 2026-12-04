// SPDX-License-Identifier: Apache-2.0
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Starling.Css.Parser;

namespace Starling.Css.Cascade;

/// <summary>
/// The custom properties of one element: its parent's map with the element's
/// own declared values on top, without copying the parent's entries.
/// Enumeration order matches a <see cref="Dictionary{TKey, TValue}"/> copied
/// from the parent and then assigned each declared value: inherited names keep
/// their position and new names follow in declaration order.
/// </summary>
internal sealed class CustomPropertyMap : IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>>
{
    // Lookups walk the chain, so a map this many layers deep is copied flat.
    private const int MaxDepth = 8;

    private readonly IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> _parent;
    private readonly Dictionary<string, IReadOnlyList<CssComponentValue>> _declared;
    private readonly List<string> _added;
    private readonly int _depth;

    private CustomPropertyMap(
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> parent,
        Dictionary<string, IReadOnlyList<CssComponentValue>> declared,
        List<string> added,
        int depth)
    {
        _parent = parent;
        _declared = declared;
        _added = added;
        _depth = depth;
    }

    /// <summary>Layers <paramref name="declared"/> over <paramref name="parent"/>.
    /// The map takes ownership of <paramref name="declared"/>, whose enumeration
    /// order is the declaration order.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> Create(
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> parent,
        Dictionary<string, IReadOnlyList<CssComponentValue>> declared)
    {
        var depth = parent is CustomPropertyMap layered ? layered._depth + 1 : 1;
        if (depth > MaxDepth)
        {
            var flat = new Dictionary<string, IReadOnlyList<CssComponentValue>>(parent, StringComparer.Ordinal);
            foreach (var (name, value) in declared)
            {
                flat[name] = value;
            }

            return flat;
        }

        var added = new List<string>();
        foreach (var name in declared.Keys)
        {
            if (!parent.ContainsKey(name))
            {
                added.Add(name);
            }
        }

        return new CustomPropertyMap(parent, declared, added, depth);
    }

    public IReadOnlyList<CssComponentValue> this[string key]
        => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

    public IEnumerable<string> Keys
    {
        get
        {
            foreach (var pair in this)
            {
                yield return pair.Key;
            }
        }
    }

    public IEnumerable<IReadOnlyList<CssComponentValue>> Values
    {
        get
        {
            foreach (var pair in this)
            {
                yield return pair.Value;
            }
        }
    }

    public int Count => _parent.Count + _added.Count;

    public bool ContainsKey(string key) => _declared.ContainsKey(key) || _parent.ContainsKey(key);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out IReadOnlyList<CssComponentValue> value)
        => _declared.TryGetValue(key, out value) || _parent.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<string, IReadOnlyList<CssComponentValue>>> GetEnumerator()
    {
        foreach (var pair in _parent)
        {
            yield return _declared.TryGetValue(pair.Key, out var own)
                ? new KeyValuePair<string, IReadOnlyList<CssComponentValue>>(pair.Key, own)
                : pair;
        }

        foreach (var name in _added)
        {
            yield return new KeyValuePair<string, IReadOnlyList<CssComponentValue>>(name, _declared[name]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
