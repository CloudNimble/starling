using System.Collections.Concurrent;
using Starling.Css.Properties;
using Starling.Css.Selectors;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Css.Cascade;

/// <summary>
/// The computed styles of a document's elements, kept between cascades.
/// <see cref="StyleEngine"/> fills it, reuses a style while its inputs hold,
/// and recomputes only the styles that the engine's invalidation methods or a
/// change of interaction state marked, plus the descendants whose parent
/// style changed.
/// </summary>
/// <remarks>
/// A cache serves one document and one rule set at a time. Hover, focus,
/// active and target state are matching inputs like any other: computing with
/// a context whose state differs from the last one restyles only the elements
/// whose pseudo-class matches that difference can change. A recomputed style
/// equal to the one it replaces keeps the old instance, so its descendants
/// stay valid.
/// </remarks>
public sealed class CascadeCache
{
    private const int Dirty = 0;

    // Reference-typed values, so a revalidation writes a field, not a node.
    private readonly ConcurrentDictionary<Element, Entry> _styles
        = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<SharingKey, SharedStyleEntry> _shared = new();
    private ConcurrentQueue<RestyledElement> _restyled = new();

    // An entry of an older generation is revalidated against its parent's
    // current style before reuse. Generation Dirty marks an entry whose own
    // selector matches may have changed.
    private int _generation = 1;

    /// <summary>The interaction state the entries were matched under; null
    /// before the first cascade.</summary>
    internal InteractionState? Interaction { get; set; }

    internal object Sync { get; } = new();

    private sealed class Entry(ComputedStyle style, ComputedStyle? parent, int generation)
    {
        public ComputedStyle Style { get; } = style;

        /// <summary>The parent style <see cref="Style"/> inherited from.</summary>
        public ComputedStyle? Parent { get; } = parent;

        public int Generation = generation;
    }

    /// <summary>Gets the style of <paramref name="element"/> when it is known
    /// to be current.</summary>
    public bool TryGet(Element element, out ComputedStyle style)
    {
        if (_styles.TryGetValue(element, out var entry) && entry.Generation == _generation)
        {
            style = entry.Style;
            return true;
        }

        style = null!;
        return false;
    }

    internal RetainedLookup Lookup(Element element, out ComputedStyle style, out ComputedStyle? parent)
    {
        if (_styles.TryGetValue(element, out var entry))
        {
            style = entry.Style;
            parent = entry.Parent;
            return entry.Generation == _generation ? RetainedLookup.Current
                : entry.Generation == Dirty ? RetainedLookup.Dirty
                : RetainedLookup.Stale;
        }

        style = null!;
        parent = null;
        return RetainedLookup.Missing;
    }

    /// <summary>Marks the entry of <paramref name="element"/> current after its
    /// inputs proved unchanged.</summary>
    internal void Revalidate(Element element)
    {
        if (_styles.TryGetValue(element, out var entry) && entry.Generation != Dirty)
        {
            entry.Generation = _generation;
        }
    }

    public void Set(Element element, ComputedStyle style)
        => _styles[element] = new Entry(style, parent: null, _generation);

    internal void Set(Element element, ComputedStyle style, ComputedStyle? parent)
        => _styles[element] = new Entry(style, parent, _generation);

    /// <summary>Drops the style of <paramref name="element"/> so the next pass
    /// recomputes it.</summary>
    public void Remove(Element element)
        => _styles.TryRemove(element, out _);

    /// <summary>Starts a batch of invalidations: every entry must prove its
    /// inputs unchanged before its next reuse, and sharing entries, which may
    /// hold styles about to change, are dropped.</summary>
    internal void BeginInvalidation()
    {
        _generation = _generation == int.MaxValue ? Dirty + 1 : _generation + 1;
        _shared.Clear();
    }

    /// <summary>Marks the selector matches of <paramref name="element"/> as
    /// possibly changed. Returns false when the cache holds no style for it.</summary>
    internal bool MarkDirty(Element element)
    {
        if (_styles.TryGetValue(element, out var entry))
        {
            entry.Generation = Dirty;
            return true;
        }

        return false;
    }

    internal void MarkAllDirty()
    {
        foreach (var (_, entry) in _styles)
        {
            entry.Generation = Dirty;
        }
    }

    /// <summary>Drops the styles of elements outside <paramref name="document"/>.</summary>
    internal void RemoveDisconnected(Document document)
    {
        foreach (var (element, _) in _styles)
        {
            if (!element.IsConnected || !ReferenceEquals(element.OwnerDocument, document))
            {
                _styles.TryRemove(element, out _);
            }
        }
    }

    internal void NoteRestyled(Element element, ComputedStyle before, ComputedStyle after)
        => _restyled.Enqueue(new RestyledElement(element, RestyledElement.ChangeBetween(before, after), before, after));

    // The element matched its selectors again and kept its style, but the
    // rules of its pseudo-elements may now match differently.
    internal void NoteRematched(Element element, ComputedStyle style)
        => _restyled.Enqueue(new RestyledElement(element, PropertyChange.BoxTree, style, style));

    /// <summary>The elements whose retained style a cascade replaced with a
    /// different one since the last call, and, while a rule targets a
    /// pseudo-element, those that matched their selectors again, in no set
    /// order. An element styled for the first time, or after its entry was
    /// removed, is not listed.</summary>
    public IReadOnlyList<RestyledElement> TakeRestyled()
    {
        if (_restyled.IsEmpty)
        {
            return [];
        }

        return [.. Interlocked.Exchange(ref _restyled, new ConcurrentQueue<RestyledElement>())];
    }

    /// <summary>Drops every style-sharing entry. Element styles stay.</summary>
    public void ClearShared()
        => _shared.Clear();

    /// <summary>
    /// Style-sharing lookup. A public hit returns the stored style for callers
    /// that know their key is valid. <see cref="StyleEngine"/> uses the
    /// internal entry path below so it can recheck selector match results before
    /// reusing the style.
    /// </summary>
    public bool TryGetShared(in SharingKey key, out ComputedStyle style)
    {
        if (_shared.TryGetValue(key, out var entry))
        {
            style = entry.Style;
            return true;
        }

        style = null!;
        return false;
    }

    public void SetShared(in SharingKey key, ComputedStyle style)
        => _shared[key] = new SharedStyleEntry(style, Validation: null);

    internal bool TryGetSharedEntry(in SharingKey key, out SharedStyleEntry entry)
        => _shared.TryGetValue(key, out entry!);

    internal void SetSharedEntry(in SharingKey key, SharedStyleEntry entry)
        => _shared[key] = entry;

    /// <summary>
    /// Iterates the per-element entries, current or not. Call while no
    /// parallel work is running.
    /// </summary>
    public IEnumerable<KeyValuePair<Element, ComputedStyle>> ElementEntries
    {
        get
        {
            foreach (var (element, entry) in _styles)
            {
                yield return new KeyValuePair<Element, ComputedStyle>(element, entry.Style);
            }
        }
    }

    public int Count => _styles.Count;

    public int SharedCount => _shared.Count;

    public void Clear()
    {
        _styles.Clear();
        _shared.Clear();
        Interaction = null;
    }
}

internal enum RetainedLookup
{
    Missing = 0,

    /// <summary>The style is current.</summary>
    Current,

    /// <summary>The style holds if its parent style is the one it inherited from.</summary>
    Stale,

    /// <summary>The element's selector matches may have changed.</summary>
    Dirty,
}

/// <summary>An element whose retained computed style a cascade replaced.
/// <paramref name="Change"/> is the strongest <see cref="PropertyRegistry.ChangeOf"/>
/// among the properties whose values changed, and
/// <see cref="PropertyChange.None"/> when only custom properties or the font
/// and length contexts descendants resolve against did.
/// <paramref name="Before"/> is the style the cascade replaced and
/// <paramref name="After"/> the one it put in its place.</summary>
public sealed record RestyledElement(Element Element, PropertyChange Change, ComputedStyle Before, ComputedStyle After)
{
    internal static PropertyChange ChangeBetween(ComputedStyle before, ComputedStyle after)
    {
        var change = PropertyChange.None;
        foreach (var property in PropertyRegistry.All)
        {
            var kind = PropertyRegistry.ChangeOf(property);
            if (kind > change && !CssValueEquality.DeepEquals(before.Get(property), after.Get(property)))
            {
                change = kind;
                if (change == PropertyChange.BoxTree)
                {
                    break;
                }
            }
        }

        return change;
    }
}

/// <summary>The pseudo-class state a context gives selector matching.</summary>
internal sealed record InteractionState(
    Element? Hovered,
    Element? Active,
    Element? Focused,
    bool FocusVisible,
    Element? Target)
{
    public static InteractionState None { get; } = new(null, null, null, false, null);

    public static InteractionState Of(SelectorMatchContext? context)
        => context is null
            ? None
            : new(context.HoveredElement, context.ActiveElement, context.FocusedElement, context.FocusVisible, context.TargetElement);

    public bool Matches(SelectorMatchContext? context)
        => context is null
            ? Hovered is null && Active is null && Focused is null && !FocusVisible && Target is null
            : ReferenceEquals(Hovered, context.HoveredElement)
                && ReferenceEquals(Active, context.ActiveElement)
                && ReferenceEquals(Focused, context.FocusedElement)
                && FocusVisible == context.FocusVisible
                && ReferenceEquals(Target, context.TargetElement);
}

/// <summary>
/// Key for the style-sharing cache. Captures every input visible to selector
/// matching for an element: tag, every attribute (covers id, class, plus
/// attribute selectors like <c>input[type=text]</c>), the parent's computed
/// style (for inherited values), and the previous element sibling's tag
/// (handles <c>:first-child</c> via null, and adjacent-sibling selectors that
/// only depend on that tag), and the shadow root of the element's tree (null
/// outside a shadow tree), because each tree has its own author sheets.
/// <para>
/// The key narrows likely matches. <see cref="StyleEngine"/> also stores the
/// source element's selector match results and rechecks them on the target
/// element before it reuses a shared style.
/// </para>
/// </summary>
public readonly struct SharingKey : IEquatable<SharingKey>
{
    public string LocalName { get; }
    public string AttributeFingerprint { get; }
    public ComputedStyle? ParentStyle { get; }
    public string? PreviousElementSiblingTag { get; }
    public ShadowRoot? ScopeRoot { get; }
    private readonly int _hash;

    public SharingKey(
        string localName,
        string attributeFingerprint,
        ComputedStyle? parentStyle,
        string? previousElementSiblingTag,
        ShadowRoot? scopeRoot)
    {
        LocalName = localName;
        AttributeFingerprint = attributeFingerprint;
        ParentStyle = parentStyle;
        PreviousElementSiblingTag = previousElementSiblingTag;
        ScopeRoot = scopeRoot;

        var h = new HashCode();
        h.Add(localName, StringComparer.Ordinal);
        h.Add(attributeFingerprint, StringComparer.Ordinal);
        h.Add(parentStyle, ReferenceEqualityComparer.Instance);
        h.Add(previousElementSiblingTag, StringComparer.Ordinal);
        h.Add(scopeRoot, ReferenceEqualityComparer.Instance);
        _hash = h.ToHashCode();
    }

    public bool Equals(SharingKey other)
        => string.Equals(LocalName, other.LocalName, StringComparison.Ordinal)
        && string.Equals(AttributeFingerprint, other.AttributeFingerprint, StringComparison.Ordinal)
        && ReferenceEquals(ParentStyle, other.ParentStyle)
        && string.Equals(PreviousElementSiblingTag, other.PreviousElementSiblingTag, StringComparison.Ordinal)
        && ReferenceEquals(ScopeRoot, other.ScopeRoot);

    public override bool Equals(object? obj) => obj is SharingKey other && Equals(other);
    public override int GetHashCode() => _hash;

    public static bool operator ==(SharingKey left, SharingKey right) => left.Equals(right);
    public static bool operator !=(SharingKey left, SharingKey right) => !left.Equals(right);
}

internal sealed record SharedStyleEntry(
    ComputedStyle Style,
    IReadOnlyList<SelectorValidationResult>? Validation);

internal readonly record struct SelectorValidationResult(
    ComplexSelector Selector,
    IReadOnlyList<RuleCondition> Conditions,
    bool Matched);
