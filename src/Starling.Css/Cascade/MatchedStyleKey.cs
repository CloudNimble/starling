// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Dom;

namespace Starling.Css.Cascade;

/// <summary>
/// Everything an element's computed style depends on once its selectors have
/// matched: the declaration blocks that matched, in cascade order with the
/// position each takes, the parent style it inherits from, the tree whose
/// sheets apply, and the text of its style attribute. Two elements with equal
/// keys compute equal styles, so they share one.
/// </summary>
/// <remarks>
/// The cascade rents one key per thread, fills it as it matches, looks it up
/// without copying, and on a miss expands its blocks into the candidate
/// declarations. <see cref="ToStored"/> makes the exact-size copy the sharing
/// map keeps. Inputs the key does not hold, such as attribute values that
/// <c>attr()</c> reads or the query container that <c>cq</c> units resolve
/// against, make the cascade skip sharing.
/// </remarks>
internal sealed class MatchedStyleKey : IEquatable<MatchedStyleKey>
{
    private MatchedBlock[] _blocks;
    private int _count;
    private ComputedStyle? _parent;
    private ShadowRoot? _tree;
    private string? _inlineStyle;
    private int _hash;

    private MatchedStyleKey(MatchedBlock[] blocks, int count)
    {
        _blocks = blocks;
        _count = count;
    }

    [ThreadStatic]
    private static MatchedStyleKey? t_scratch;

    /// <summary>An empty key to fill while matching, which
    /// <see cref="Return"/> gives back. A nested cascade on the same thread
    /// rents a new one.</summary>
    public static MatchedStyleKey Rent()
    {
        var key = t_scratch ?? new MatchedStyleKey(new MatchedBlock[16], 0);
        t_scratch = null;
        return key;
    }

    public static void Return(MatchedStyleKey key)
    {
        Array.Clear(key._blocks, 0, key._count);
        key._count = 0;
        key._parent = null;
        key._tree = null;
        key._inlineStyle = null;
        key._hash = 0;
        key.ReadsAttributes = false;
        t_scratch = key;
    }

    public int Count => _count;

    /// <summary>Whether a matched block calls attr(), whose values the key
    /// does not hold.</summary>
    public bool ReadsAttributes { get; private set; }

    public ref readonly MatchedBlock this[int index] => ref _blocks[index];

    public void Add(
        IReadOnlyList<CssDeclaration> declarations,
        StyleOrigin origin,
        Specificity specificity,
        int layerIndex,
        string? layerPath,
        int contextRank,
        int scopeProximity,
        bool readsAttributes)
    {
        ReadsAttributes |= readsAttributes;
        if (_count == _blocks.Length)
        {
            Array.Resize(ref _blocks, _blocks.Length * 2);
        }

        _blocks[_count++] = new MatchedBlock(declarations, origin, specificity, layerIndex, layerPath, contextRank, scopeProximity);
    }

    /// <summary>Adds the inputs that come after matching and fixes the hash.</summary>
    public void Complete(ComputedStyle? parent, ShadowRoot? tree, string? inlineStyle)
    {
        _parent = parent;
        _tree = tree;
        _inlineStyle = inlineStyle;
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(parent));
        hash.Add(RuntimeHelpers.GetHashCode(tree));
        hash.Add(inlineStyle is null ? 0 : string.GetHashCode(inlineStyle, StringComparison.Ordinal));
        for (var i = 0; i < _count; i++)
        {
            ref readonly var block = ref _blocks[i];
            hash.Add(RuntimeHelpers.GetHashCode(block.Declarations));
            hash.Add(block.Specificity);
            hash.Add(block.LayerIndex);
            hash.Add(block.ContextRank);
            hash.Add(block.ScopeProximity);
        }

        _hash = hash.ToHashCode();
    }

    /// <summary>A copy that owns exact-size storage, for the sharing map.</summary>
    public MatchedStyleKey ToStored() => new(_blocks[.._count], _count)
    {
        _parent = _parent,
        _tree = _tree,
        _inlineStyle = _inlineStyle,
        _hash = _hash,
    };

    public bool Equals(MatchedStyleKey? other)
    {
        if (other is null || other._hash != _hash || other._count != _count
            || !ReferenceEquals(other._parent, _parent) || !ReferenceEquals(other._tree, _tree)
            || !string.Equals(other._inlineStyle, _inlineStyle, StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 0; i < _count; i++)
        {
            if (!_blocks[i].Same(other._blocks[i]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as MatchedStyleKey);

    public override int GetHashCode() => _hash;
}

/// <summary>The declarations of one matched rule and the cascade position
/// they take for the element.</summary>
internal readonly record struct MatchedBlock(
    IReadOnlyList<CssDeclaration> Declarations,
    StyleOrigin Origin,
    Specificity Specificity,
    int LayerIndex,
    string? LayerPath,
    int ContextRank,
    int ScopeProximity)
{
    public bool Same(in MatchedBlock other)
        => ReferenceEquals(Declarations, other.Declarations)
            && Origin == other.Origin
            && Specificity == other.Specificity
            && LayerIndex == other.LayerIndex
            && string.Equals(LayerPath, other.LayerPath, StringComparison.Ordinal)
            && ContextRank == other.ContextRank
            && ScopeProximity == other.ScopeProximity;
}
