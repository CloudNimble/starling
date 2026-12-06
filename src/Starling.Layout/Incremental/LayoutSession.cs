using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common.Diagnostics;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Layout.Block;
using Starling.Layout.Box;
using Starling.Layout.Position;
using Starling.Layout.Text;
using Starling.Layout.Tree;

namespace Starling.Layout.Incremental;

/// <summary>
/// A persistent layout context that lays a document out once and then, on each
/// later frame, recomputes only the subtrees a mutation touched — the core of
/// incremental layout (see the incremental-layout plan §3, §5–6).
/// </summary>
/// <remarks>
/// <para>The session retains the box tree and an element/text-node → box map
/// across frames. Each frame it drains the document's
/// <see cref="Document.DrainLayoutMutations">layout-mutation batch</see>,
/// marks the changed subtrees (and any element with an in-flight
/// animation/transition, whose style changes off the clock) dirty along the
/// root-to-change path, then re-runs the block pass. Clean subtrees with an
/// unchanged constraint space are reused in place — repositioned in O(1)
/// because every <see cref="Box.Box.Frame"/> is parent-relative, never
/// recomputed or re-shaped.</para>
/// <para>Soundness comes from the reuse key: a box is reused only when it is
/// not on a dirty path <em>and</em> its constraint space is unchanged. Anything
/// the reconciler cannot prove safe — a structural change, a display-level flip,
/// a viewport resize, an unmapped target — falls back to a full rebuild, which
/// is always correct. The dual-run verifier (<c>LayoutVerifier</c>)
/// guards the whole thing: incremental output is checked against a full rebuild.</para>
/// </remarks>
public sealed class LayoutSession
{
    private StyleEngine _style;
    private readonly IImageResolver _images;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _log;

    // Persistent across frames: the retained tree and its lookup maps.
    private readonly Dictionary<Element, Box.Box> _elementMap = new();

    // Whether the retained tree's generated text reads a counter, and whether
    // a rebuild since the last recount may have moved a counter.
    private bool _countersInUse;
    private bool _needsRecount;
    private readonly Dictionary<Starling.Dom.Text, TextBox> _textMap = new();
    private BlockBox? _root;
    private Size _viewport;

    // Scroll-measurement scoping.
    // The sink collects the scroll containers a relayout actually re-laid (via
    // BlockLayout.NoteRelaid); the scratch list audits store entries against
    // the live tree. Both are reused across frames — no per-frame allocation.
    private readonly List<Box.Box> _relaidScrollers = [];
    private readonly List<Element> _scrollEntryScratch = [];

    // True while the per-box scroll-extent caches mirror the retained tree:
    // set after any pass that measured with a store attached, cleared by a
    // pass that relaid without one (its invalidation hooks were off). While
    // false, the next measured pass runs the full, cache-distrusting measure.
    private bool _scrollCachesCoherent;

    // Set while the retained tree is what a script layout from scratch builds.
    private ScriptBuild? _scriptBuild;

    // The cascade cache of the last full build's final pass.
    private CascadeCache? _builtStyles;

    // Elements whose subtrees the next script layout restyles because the
    // session switched to an engine with other sheets.
    private readonly List<Element> _ruleChangeRoots = [];

    public LayoutSession(StyleEngine style, IImageResolver? images = null, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(style);
        _style = style;
        _images = images ?? NullImageResolver.Instance;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _log = _loggerFactory.CreateLogger<LayoutSession>();
    }

    /// <summary>The retained box tree's root, or null before the first layout.</summary>
    public BlockBox? Root => _root;

    /// <summary>Advances whenever a layout changes the tree under <see cref="Root"/>: a
    /// rebuild, a relayout, or a script layout. Equal versions mean equal geometry.</summary>
    public int Version { get; private set; }

    // The elements that animated in the last frame, and those of this one.
    private HashSet<Element> _animatedBefore = new(ReferenceEqualityComparer.Instance);
    private HashSet<Element> _animatedNow = new(ReferenceEqualityComparer.Instance);

    // The elements this frame built again.
    private readonly HashSet<Element> _relaidNow = new(ReferenceEqualityComparer.Instance);

    // What the last frame laid out with. A frame with the same inputs, no
    // mutations and nothing animated that moves geometry keeps the tree as is.
    private (ITextMeasurer Measurer, int Scroll, int Images)? _laidOutWith;

    /// <summary>The style engine every layout of this session cascades with.</summary>
    public StyleEngine Style => _style;

    /// <summary>
    /// Switch to <paramref name="style"/>, an engine for the same media and
    /// fonts whose sheets differ from <see cref="Style"/>'s, and keep the
    /// retained tree. The next <see cref="LayoutForScript"/> restyles the
    /// subtrees the changed sheets can match. Returns false, and changes
    /// nothing, when the session holds no script layout or the sheets can
    /// restyle more than such subtrees; the caller then starts a new session.
    /// </summary>
    public bool TryAdoptStyle(StyleEngine style, Document document)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(document);
        if (_scriptBuild is not { } built
            || !StyleEngine.SameInteractionState(style.InteractionContext, built.Interaction)
            || style.RuleInputChangeRoots(built.Inputs, document) is not { } roots)
        {
            return false;
        }

        var inputs = style.CaptureRuleInputs();

        // The retained styles resolved cq units and container queries
        // against these sizes.
        style.ContainerSizeLookup = _style.ContainerSizeLookup;
        style.ContainerSizeReads = _style.ContainerSizeReads;
        _style = style;
        _ruleChangeRoots.AddRange(roots);
        _scriptBuild = built with { Inputs = inputs };
        return true;
    }

    /// <summary>
    /// When set, every incremental relayout is checked against a full rebuild of
    /// the same document and the first geometry divergence is logged — the plan's
    /// incremental-vs-full harness flip (§2g). Doubles layout cost, so it is a
    /// debug/CI safety net; defaults to the <c>STARLING_LAYOUT_VERIFY</c> switch.
    /// </summary>
    public bool VerifyAgainstFullRebuild { get; init; } = Verification.LayoutVerifier.Enabled;

    /// <summary>
    /// Optional per-document scroll store.
    /// Same contract as <see cref="LayoutEngine.ScrollState"/>: each
    /// <see cref="Layout"/> call runs under the store's layout gate, then
    /// measures scrollports + scrollable overflow and re-clamps stored
    /// offsets. The offset itself never enters <see cref="ConstraintSpace"/>
    /// or any other reuse key — scrolling must not dirty layout.
    /// </summary>
    public Scroll.ScrollStateStore? ScrollState { get; set; }

    /// <summary>
    /// Lay <paramref name="document"/> out at <paramref name="viewport"/>,
    /// reusing the retained tree where the mutation batch lets us. The first
    /// call (and any call the reconciler can't handle incrementally) does a full
    /// rebuild. Returns the laid-out root.
    /// </summary>
    public BlockBox Layout(
        Document document, Size viewport, ITextMeasurer measurer, double? nowMs, CancellationToken abort = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(measurer);

        var batch = document.DrainLayoutMutations();

        var scroll = ScrollState;
        var laidOutWith = _laidOutWith;
        _laidOutWith = null;
        bool? reconciled = null;
        if (batch.Count == 0 && _root is { SubtreeDirty: false } && viewport == _viewport
            && laidOutWith == (measurer, scroll?.OffsetVersion ?? 0, _images.Version))
        {
            reconciled = TryReconcile(batch, nowMs);
            if (reconciled == true && !_root.SubtreeDirty)
            {
                _laidOutWith = laidOutWith;
                return _root;
            }
        }

        var laidOut = false;
        scroll?.BeginLayoutPass();
        try
        {
            ResetScrollQueue(); // an aborted earlier pass must not leak queue flags
            // Pessimistically mark the caches incoherent for the duration of
            // the pass: if it throws (navigation supersede, Stop abort) after
            // stamping some scrollers, their queue entries are gone and a
            // later scoped pass would never re-measure them. The success
            // paths below re-assert coherence.
            var cachesWereCoherent = _scrollCachesCoherent;
            _scrollCachesCoherent = false;

            if (_root is not null && viewport == _viewport && (reconciled ?? TryReconcile(batch, nowMs)))
            {
                // Scoped scroll measurement needs the extent caches to mirror
                // the tree, which holds only if every relayout since the last
                // full measure ran with the invalidation hooks (sink) on.
                var scoped = scroll is not null && cachesWereCoherent;
                using (StarlingTelemetry.Span("layout", "incremental.relayout"))
                {
                    RunLayout(measurer, viewport, abort, incremental: true,
                        scrollSink: scoped ? _relaidScrollers : null);
                }

                StarlingTelemetry.Counter("layout.incremental.relayout", 1);
                if (VerifyAgainstFullRebuild)
                {
                    Verify(document, viewport, measurer, nowMs, abort);
                }

                if (scoped)
                {
                    MeasureScrollScoped(scroll!, viewport);
                }
                else
                {
                    MeasureScroll(scroll, viewport);
                }

                _scrollCachesCoherent = scroll is not null;
                laidOut = true;
                return _root;
            }

            using (StarlingTelemetry.Span("layout", "incremental.full_rebuild"))
            {
                FullBuild(document, viewport, measurer, nowMs, abort);
            }

            _animatedBefore.Clear();
            if (nowMs is not null)
            {
                _animatedBefore.UnionWith(_style.AnimationEngine.ActiveElements);
                _animatedBefore.UnionWith(_style.TransitionEngine.ActiveElements);
                _animatedBefore.UnionWith(_style.Compositor.CustomPropertyLayoutTargets());
            }

            StarlingTelemetry.Counter("layout.incremental.full_rebuild", 1);
            MeasureScroll(scroll, viewport);
            _scrollCachesCoherent = scroll is not null;
            laidOut = true;
            return _root!;
        }
        finally
        {
            Version++;
            scroll?.EndLayoutPass();
            if (laidOut)
            {
                _laidOutWith = (measurer, scroll?.OffsetVersion ?? 0, _images.Version);
            }
        }
    }

    /// <summary>
    /// Lay <paramref name="document"/> out for script reads of geometry and
    /// computed style. The result equals a layout from scratch with
    /// <see cref="Style"/>, <paramref name="measurer"/> and the session's images.
    /// </summary>
    /// <remarks>The retained tree is reused when the document's style change
    /// log lists every change since the last such layout and the selectors
    /// confine each change to a subtree: an inline style or attribute write
    /// restyles its element's subtree, or its parent's subtree under a sibling
    /// selector, and a child list or text change restyles its parent's subtree.
    /// A change that can alter a <c>:has()</c> match outside that, and an inline
    /// style write while a selector reads the <c>style</c> attribute, rebuild
    /// the document. Those subtrees are restyled and rebuilt and the changed
    /// paths laid out again. The rule inputs, container sizes, measurer and
    /// images the tree was built with must also hold; otherwise the document
    /// is rebuilt.</remarks>
    public BlockBox LayoutForScript(Document document, Size viewport, ITextMeasurer measurer, CancellationToken abort)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(measurer);

        Version++;
        _laidOutWith = null;
        var missedChanges = document.StyleChangeDrains != _scriptBuild?.Drains;
        var logComplete = QueryContainers.DrainStyleChanges(document, out var changes) && !missedChanges;
        var built = _scriptBuild;
        // Cleared until this layout completes: an aborted pass leaves the tree
        // part rebuilt.
        _scriptBuild = null;
        List<Element> ruleChangeRoots = [.. _ruleChangeRoots];
        _ruleChangeRoots.Clear();

        var scroll = ScrollState;
        scroll?.BeginLayoutPass();
        try
        {
            ResetScrollQueue();
            var cachesWereCoherent = _scrollCachesCoherent;
            _scrollCachesCoherent = false;

            if (logComplete
                && built is not null
                && viewport == _viewport
                && built.Holds(_style, measurer, _images)
                && ResetRecount()
                && RestyleChanged(changes, ruleChangeRoots, built.Styles)
                && RecountIfNeeded(nowMs: null))
            {
                var scoped = scroll is not null && cachesWereCoherent;
                RunLayout(measurer, viewport, abort, incremental: true, scrollSink: scoped ? _relaidScrollers : null);
                if (QueryContainers.SizesHold(built.ContainerSizes, _root!))
                {
                    if (VerifyAgainstFullRebuild)
                    {
                        Verify(document, viewport, measurer, nowMs: null, abort);
                    }

                    if (scoped)
                    {
                        MeasureScrollScoped(scroll!, viewport);
                    }
                    else
                    {
                        MeasureScroll(scroll, viewport);
                    }

                    _scrollCachesCoherent = scroll is not null;
                    _scriptBuild = built with { Drains = document.StyleChangeDrains };
                    return _root!;
                }

                ResetScrollQueue();
            }

            FullBuild(document, viewport, measurer, nowMs: null, abort);
            MeasureScroll(scroll, viewport);
            _scrollCachesCoherent = scroll is not null;
            if (QueryContainers.ConvergedSizes(document) is { } sizes)
            {
                _scriptBuild = new ScriptBuild(_style.CaptureRuleInputs(), sizes, _style.ContainerSizeLookup, measurer, _images.Version)
                {
                    Drains = document.StyleChangeDrains,
                    Styles = _builtStyles!,
                    Interaction = _style.InteractionContext,
                };
            }

            return _root!;
        }
        finally
        {
            scroll?.EndLayoutPass();
        }
    }

    // Rebuilds the box subtree of each element whose subtree the changes can
    // restyle. Returns false when a change can restyle more than subtrees or
    // a subtree cannot be rebuilt in place. A change under a node that has
    // since left the document is covered by that node's removal.
    private bool RestyleChanged(IReadOnlyList<StyleChange> changes, List<Element> ruleChangeRoots, CascadeCache styles)
    {
        if (changes.Count == 0 && ruleChangeRoots.Count == 0)
        {
            return true;
        }

        HashSet<Node>? changedChildren = null;
        foreach (var change in changes)
        {
            switch (change)
            {
                case ChildInsertedChange inserted:
                    (changedChildren ??= []).Add(inserted.Child);
                    break;
                case TextChange text:
                    (changedChildren ??= []).Add(text.Text);
                    break;
            }
        }

        var roots = new List<Node>(ruleChangeRoots);
        // Roots whose own style the changes keep.
        var keptRoots = new List<Node>();
        foreach (var change in changes)
        {
            switch (change)
            {
                case InlineStyleChange write:
                    if (_style.ReferencedAttributeNames.Contains("style"))
                    {
                        return false;
                    }

                    roots.Add(write.Element);
                    break;

                case AttributeChange write:
                    if (!AddReachRoot(roots, write.Element, _style.AttributeChangeReach(write.Element, write.Name, write.OldValue)))
                    {
                        return false;
                    }

                    break;

                // Selectors match in the node tree, so only the host's flat
                // tree restyles.
                case FlatTreeChange flat:
                    roots.Add(flat.Host);
                    break;

                case CustomElementStateChange state:
                    if (!AddReachRoot(roots, state.Element, _style.DefinedChangeReach()))
                    {
                        return false;
                    }

                    break;

                case StatePseudoClassChange pseudo:
                    if (!AddReachRoot(roots, pseudo.Element, _style.StatePseudoClassChangeReach(pseudo.PseudoClass)))
                    {
                        return false;
                    }

                    break;

                case ChildInsertedChange inserted:
                    if (!AddChildListRoot(roots, keptRoots, inserted.Parent, inserted.Child, changedChildren))
                    {
                        return false;
                    }

                    break;

                case ChildRemovedChange removed:
                    if (!AddChildListRoot(roots, keptRoots, removed.Parent, removed.Child, changedChildren))
                    {
                        return false;
                    }

                    break;

                case TextChange { Text: var text, WasEmpty: var wasEmpty }:
                    if (text.ParentNode is { } holder)
                    {
                        var emptinessChanged = _style.UsesEmpty && wasEmpty != (text.Data.Length == 0);
                        if (emptinessChanged)
                        {
                            roots.Add(holder.ParentNode ?? holder);
                        }
                        else
                        {
                            keptRoots.Add(holder);
                        }
                    }

                    break;

                default:
                    return false;
            }
        }

        return RebuildRoots(roots, keptRoots, styles);
    }

    private static bool AddReachRoot(List<Node> roots, Element element, StyleChangeReach reach)
    {
        switch (reach)
        {
            case StyleChangeReach.Subtree:
                roots.Add(element);
                return true;
            case StyleChangeReach.None:
                return true;
            case StyleChangeReach.ParentSubtree:
                if (element.ParentNode is { } parent)
                {
                    roots.Add(parent);
                }

                return true;
            default:
                return false;
        }
    }

    private bool AddChildListRoot(List<Node> roots, List<Node> keptRoots, Node parent, Node child, HashSet<Node>? changedChildren)
    {
        var reach = _style.ChildListChangeReach(parent, child);
        if (reach == StyleChangeReach.Document)
        {
            return false;
        }

        // A :has(> X) match or :empty on the parent decides its own style and,
        // through sibling combinators, its siblings'.
        var parentMatchChanges = reach == StyleChangeReach.ParentSubtree
            || (_style.UsesEmpty && !HasUnchangedContent(parent, changedChildren));
        if (parentMatchChanges)
        {
            roots.Add(Up(parent) ?? parent);
        }
        else
        {
            keptRoots.Add(parent);
        }

        return true;
    }

    // True when the node keeps a child that makes it non-empty both before
    // and after the changes.
    private static bool HasUnchangedContent(Node node, HashSet<Node>? changedChildren)
    {
        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
        {
            if (changedChildren?.Contains(child) == true)
            {
                continue;
            }

            if (child is Element || (child is Starling.Dom.Text text && text.Data.Length != 0))
            {
                return true;
            }
        }

        return false;
    }

    private bool RebuildRoots(List<Node> roots, List<Node> keptRoots, CascadeCache styles)
    {
        var elements = new HashSet<Element>();
        foreach (var root in roots.Concat(keptRoots))
        {
            if (!root.IsConnected || IsHidden(root, styles, ownStyleKept: keptRoots.Contains(root)))
            {
                continue;
            }

            if (MappedAncestorOrSelf(root) is not { } element)
            {
                return false;
            }

            elements.Add(element);
        }

        foreach (var element in elements)
        {
            if (!HasAncestorIn(element, elements) && !RebuildWithin(element, styles))
            {
                return false;
            }
        }

        return true;
    }

    // True when the retained style of an ancestor, or of the node when the
    // changes keep its style, has display: none. Either nothing at or below
    // the node renders, or that style is stale because the element lies in a
    // restyled subtree, whose rebuild covers the node.
    private static bool IsHidden(Node node, CascadeCache styles, bool ownStyleKept)
    {
        for (var n = ownStyleKept ? node : Up(node); n is not null; n = Up(n))
        {
            if (n is Element ancestor
                && styles.TryGet(ancestor, out var style)
                && style.Get(PropertyId.Display) is CssKeyword { Name: var display }
                && display.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // A level change or split re-buckets the parent's children, so a refused
    // rebuild retries at the nearest ancestors with boxes before the caller
    // rebuilds the document. The styles outside the rebuilt subtree stay valid
    // in the retained cache, since the changes restyle only that subtree.
    private bool RebuildWithin(Element element, CascadeCache styles)
    {
        const int MaxAncestorRetries = 3;
        styles.ClearShared();
        for (var attempt = 0; attempt <= MaxAncestorRetries; attempt++)
        {
            QueryContainers.RemoveSubtree(styles, element);
            if (RebuildAndSplice(element, nowMs: null, styles))
            {
                return true;
            }

            if (Up(element) is not { } up || MappedAncestorOrSelf(up) is not { } ancestor)
            {
                return false;
            }

            element = ancestor;
        }

        return false;
    }

    // The nearest element at or above the node that has a box. Its rebuild
    // covers the node's subtree, wherever display: contents or none puts it.
    private Element? MappedAncestorOrSelf(Node node)
    {
        for (Node? n = node; n is not null; n = Up(n))
        {
            if (n is Element element && _elementMap.ContainsKey(element))
            {
                return element;
            }
        }

        return null;
    }

    private static bool HasAncestorIn(Element element, HashSet<Element> elements)
    {
        for (var n = Up(element); n is not null; n = Up(n))
        {
            if (n is Element ancestor && elements.Contains(ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static Node? Up(Node node) => node.ParentNode ?? (node as ShadowRoot)?.Host;

    /// <summary>What the last <see cref="LayoutForScript"/> built its tree with.</summary>
    private sealed record ScriptBuild(
        StyleEngine.RuleInputs Inputs,
        Dictionary<Element, QueryContainer> ContainerSizes,
        Func<Element, QueryContainer?>? ContainerLookup,
        ITextMeasurer Measurer,
        int ImageVersion)
    {
        /// <summary>The style change log drain count after that layout.</summary>
        public required int Drains { get; init; }

        /// <summary>The computed styles the tree holds, which a restyle
        /// updates in place.</summary>
        public required CascadeCache Styles { get; init; }

        /// <summary>The hover, focus, active and target state the tree was
        /// styled under.</summary>
        public required Starling.Css.Selectors.SelectorMatchContext? Interaction { get; init; }

        public bool Holds(StyleEngine style, ITextMeasurer measurer, IImageResolver images)
            => ReferenceEquals(measurer, Measurer)
                && images.Version == ImageVersion
                && ReferenceEquals(style.ContainerSizeLookup, ContainerLookup)
                && StyleEngine.SameInteractionState(style.InteractionContext, Interaction)
                && style.HasRuleInputs(Inputs);
    }

    /// <summary>Full post-layout scroll measurement + offset re-clamp — see
    /// <see cref="ScrollState"/>. Distrusts and rewrites the per-box extent
    /// caches, so it is the path that (re)establishes cache coherence. No-op
    /// without a store.</summary>
    private void MeasureScroll(Scroll.ScrollStateStore? scroll, Size viewport)
    {
        if (scroll is null)
        {
            return;
        }

        Scroll.ScrollOverflowMeasurer.Measure(_root!, viewport, scroll);
        scroll.ReconcileAfterLayout();
    }

    /// <summary>
    /// Scoped post-layout scroll measurement for an incremental relayout: the
    /// document extent reconciles from the per-box extent caches (only relaid
    /// chains recompute), and only the scroll containers the pass actually
    /// re-laid — the sink <c>BlockLayout.NoteRelaid</c> filled — re-record
    /// their geometry. An untouched scroller's entry is left exactly as the
    /// last pass measured it, which is still exact: a subtree the pass neither
    /// laid nor moved measures the same. This is what keeps a per-frame
    /// animation tick from paying the full O(n) measure walk every frame.
    /// </summary>
    private void MeasureScrollScoped(Scroll.ScrollStateStore scroll, Size viewport)
    {
        Scroll.ScrollOverflowMeasurer.MeasureScoped(_root!, viewport, scroll, _relaidScrollers);
        _relaidScrollers.Clear(); // queue flags were cleared box-by-box above

        // The relaid queue cannot vouch for every entry. Audit each one
        // against the live tree: drop entries whose element left the tree or
        // stopped producing a scroll container (the scoped equivalent of the
        // full path's generation drop), and re-measure scrollers the stamp
        // seams cannot see (inline-formatting content re-lays without
        // stamping). Entry counts are small — the page's scroller count.
        scroll.CollectEntryElements(_scrollEntryScratch);
        foreach (var el in _scrollEntryScratch)
        {
            if (!_elementMap.TryGetValue(el, out var box)
                || !IsAttached(box)
                || (Scroll.ScrollOverflowMeasurer.Classify(box) & Scroll.ScrollBoxFlags.ScrollContainer) == 0)
            {
                scroll.RemoveEntry(el);
            }
            else if (!Scroll.ScrollOverflowMeasurer.IsStampReachable(box))
            {
                Scroll.ScrollOverflowMeasurer.MeasureContainerUncached(box, scroll);
            }
        }

        scroll.ClampAllEntries();
    }

    /// <summary>True when <paramref name="box"/> still hangs off the retained
    /// root. Detached subtrees keep their parent pointers into the old slot,
    /// so the splice points null the replaced box's parent (see
    /// <see cref="RebuildAndSplice"/>) to make this check sound.</summary>
    private bool IsAttached(Box.Box box)
    {
        for (Box.Box? b = box; b is not null; b = b.Parent)
        {
            if (ReferenceEquals(b, _root))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Clear the relaid-scroller queue and its per-box flags. Runs at
    /// the top of every pass so an aborted pass cannot leave a box marked
    /// queued forever (which would silently skip its future re-measures).</summary>
    private void ResetScrollQueue()
    {
        foreach (var b in _relaidScrollers)
        {
            b.ScrollMeasureQueued = false;
        }

        _relaidScrollers.Clear();
    }

    /// <summary>
    /// Dual-run check (plan §2g): rebuild <paramref name="document"/> from
    /// scratch the always-correct way and compare it to the just-produced
    /// incremental tree, logging the first geometry divergence. This is how a
    /// stale-but-plausible reuse — the worst incremental-layout failure — is
    /// caught before it reaches a user.
    /// </summary>
    private void Verify(Document document, Size viewport, ITextMeasurer measurer, double? nowMs, CancellationToken abort)
    {
        using var _ = StarlingTelemetry.Span("layout", "incremental.verify");
        var reference = new BoxTreeBuilder(_style, _images, nowMs).Build(document, new CascadeCache());
        var block = new BlockLayout(measurer, viewport, abort, incremental: false);
        block.Layout(reference);
        // Same sticky mode as the produced tree: with a store attached, sticky
        // frames stay natural on both sides (the reference pass re-records
        // identical constraints, a harmless overwrite); without one, both
        // sides apply the clamped-relative fallback.
        new PositionLayout(block, viewport, ScrollState).LayoutPositioned(reference);

        var divergence = Verification.LayoutVerifier.FindFirstDivergence(_root!, reference);
        if (divergence is { } d)
        {
            StarlingTelemetry.Counter("layout.incremental.divergent", 1);
            LayoutSessionLog.IncrementalDivergence(_log, d.ToString());
        }
        else
        {
            StarlingTelemetry.Counter("layout.incremental.verify_ok", 1);
        }
    }

    private void FullBuild(Document document, Size viewport, ITextMeasurer measurer, double? nowMs, CancellationToken abort)
    {
        _viewport = viewport;
        QueryContainers.Layout(document, _style, retainStyles: false, cache =>
        {
            _elementMap.Clear();
            _textMap.Clear();
            var builder = new BoxTreeBuilder(_style, _images, nowMs, _elementMap, _textMap);
            _root = builder.Build(document, cache);
            _countersInUse = builder.CountersRead;
            _builtStyles = cache;
            RunLayout(measurer, viewport, abort, incremental: true);
            return _root;
        });
    }

    private void RunLayout(
        ITextMeasurer measurer, Size viewport, CancellationToken abort, bool incremental,
        List<Box.Box>? scrollSink = null)
    {
        var root = _root!;
        var block = new BlockLayout(measurer, viewport, abort, incremental) { RelaidScrollerSink = scrollSink };
        block.Layout(root);
        var positioning = new PositionLayout(block, viewport, ScrollState);
        positioning.LayoutPositioned(root);
    }

    /// <summary>
    /// Apply <paramref name="batch"/> to the retained tree, marking changed
    /// subtrees dirty. Returns false — asking the caller to fall back to a full
    /// rebuild — for any change the reconciler can't apply safely in place
    /// (structural change, display-level flip, unmapped target).
    /// </summary>
    private bool TryReconcile(IReadOnlyList<LayoutMutation> batch, double? nowMs)
    {
        // A mutation can resize a query container and restyle descendants
        // outside the dirty path; only the full build re-measures containers.
        if (_style.ContainerSizeLookup is not null)
        {
            return false;
        }

        ResetRecount();
        foreach (var m in batch)
        {
            switch (m.Kind)
            {
                case LayoutChangeKind.TextChanged:
                    if (m.Target is not Starling.Dom.Text text
                        || !_textMap.TryGetValue(text, out var textBox))
                    {
                        return false;
                    }

                    textBox.Text = text.Data;
                    textBox.Fragments.Clear(); // force the inline pass to re-shape
                    MarkDirtyPath(textBox);
                    break;

                case LayoutChangeKind.LayoutRelevantAttr:
                    if (m.Target is not Element attrEl || !RebuildAndSplice(attrEl, nowMs, new CascadeCache()))
                    {
                        return false;
                    }

                    break;

                // A child was inserted/removed under the target. Splice the one
                // changed child into the parent's box children, reusing the
                // unchanged siblings' laid-out subtrees, and re-bucket the parent's
                // inline run (plan §3a + §3b). Falls back to a full rebuild when a
                // :has()/:empty selector means the change could restyle outside the
                // parent, or when the parent isn't a mapped element.
                case LayoutChangeKind.ChildInserted:
                case LayoutChangeKind.ChildRemoved:
                    if (_style.StructuralChangeNeedsFullRebuild)
                    {
                        return false;
                    }

                    if (m.Target is not Element parent || !SpliceChildren(parent, nowMs))
                    {
                        return false;
                    }

                    break;

                case LayoutChangeKind.StyleSheetsChanged:
                    return false;
            }
        }

        // An animation or transition changes its target's computed style off the
        // clock, with no DOM mutation to record — so mark every active target
        // dirty and re-cascade it at the current frame time. (Both engines key on
        // Element; ones that produce no box, e.g. display:none, are skipped.)
        //
        // BUT only when the animated property can actually move geometry. A
        // transform / opacity / color / shadow animation is paint- or
        // composite-time: the painter samples it off the clock at paint time, so
        // the box tree is unchanged and a relayout would be pure waste. Skipping
        // it matters a lot on real pages: an animated element usually sits inside
        // a flex / grid container, and marking it dirty forces that whole
        // formatting context to re-lay (and re-measure all its text) every frame
        // — the animations demo, whose cards are flex items, was doing ~46 text
        // measures and ~9 ms of layout per frame for transform-only spins.
        if (nowMs is not null)
        {
            var animated = _animatedNow;
            animated.Clear();
            _relaidNow.Clear();
            foreach (var el in _style.AnimationEngine.ActiveElements)
            {
                animated.Add(el);
                if (!RelayoutAnimated(el, _style.AnimationEngine.HasLayoutAffectingProperty(el), nowMs))
                {
                    return false;
                }
            }

            foreach (var el in _style.TransitionEngine.ActiveElements)
            {
                animated.Add(el);
                if (!RelayoutAnimated(el, _style.TransitionEngine.HasLayoutAffectingProperty(el), nowMs))
                {
                    return false;
                }
            }

            // Restyling an element recomputes its frame, so the targets are copied first.
            foreach (var el in _style.Compositor.CustomPropertyLayoutTargets().ToArray())
            {
                animated.Add(el);
                if (!RelayoutAnimated(el, affectsLayout: true, nowMs))
                {
                    return false;
                }
            }

            // A box built while its element animated holds that frame's style,
            // so an element that stopped animating is built again from its own.
            foreach (var el in _animatedBefore)
            {
                if (!animated.Contains(el) && !RelayoutAnimated(el, affectsLayout: true, nowMs))
                {
                    return false;
                }
            }

            (_animatedBefore, _animatedNow) = (animated, _animatedBefore);
        }

        return RecountIfNeeded(nowMs);
    }

    private bool ResetRecount()
    {
        _needsRecount = false;
        return true;
    }

    /// <summary>
    /// A rebuilt subtree is built without the counters of the elements before
    /// it, and an inserted or removed element moves the counters after it.
    /// Recomputes the counters over the retained tree and lays out again only
    /// the generated text whose value changed. Returns false when the change
    /// needs a full rebuild.
    /// </summary>
    private bool RecountIfNeeded(double? nowMs)
    {
        if (!_needsRecount || !_countersInUse || _root is null)
        {
            return true;
        }

        var changed = new List<Box.Box>();
        var builder = new BoxTreeBuilder(_style, _images, nowMs, _elementMap, _textMap);
        if (!builder.RecountCounters(_root, changed))
        {
            return false;
        }

        foreach (var box in changed)
        {
            MarkDirtyPath(box);
        }

        return true;
    }

    private bool SpliceChildren(Element parent, double? nowMs)
    {
        if (!_elementMap.TryGetValue(parent, out var parentBox))
        {
            return false;
        }

        var builder = new BoxTreeBuilder(_style, _images, nowMs, _elementMap, _textMap);
        if (!builder.SpliceChildren(parent, parentBox))
        {
            return false;
        }

        _countersInUse |= builder.CountersRead;
        _needsRecount = true;

        MarkDirtyPath(parentBox);
        return true;
    }

    // Builds again, once per frame, the box an animated element's frame
    // changes; false when that forces a full rebuild.
    private bool RelayoutAnimated(Element element, bool affectsLayout, double? nowMs)
    {
        var target = OuterSvg(element) ?? (affectsLayout ? element : null);
        return target is null || !_relaidNow.Add(target) || MarkAnimated(target, nowMs);
    }

    // An inline svg draws its shapes into one image when its box is built,
    // so whatever a shape animates builds the outermost svg's box again.
    private static Element? OuterSvg(Element element)
    {
        if (element.Namespace != Dom.Svg.SvgElement.SvgNamespace)
        {
            return null;
        }

        var outer = element;
        while (outer.ParentElement is { Namespace: Dom.Svg.SvgElement.SvgNamespace } parent)
        {
            outer = parent;
        }

        return outer;
    }

    private bool MarkAnimated(Element el, double? nowMs)
    {
        if (!_elementMap.TryGetValue(el, out _))
        {
            return true; // no box (display:none) — nothing to do
        }

        return RebuildAndSplice(el, nowMs, new CascadeCache());
    }

    /// <summary>
    /// Rebuild <paramref name="element"/>'s box subtree (re-cascading it at
    /// <paramref name="nowMs"/>) and splice it into the retained tree in place of
    /// its old box, then mark the path dirty. A box that changed level joins
    /// its parent's children, which are bucketed again. Returns false (forcing
    /// a full rebuild) if the element isn't mapped, is the root, no longer
    /// produces a single box, or changed level where the parent's children
    /// cannot be bucketed again.
    /// </summary>
    private bool RebuildAndSplice(Element element, double? nowMs, CascadeCache styles)
    {
        if (!_elementMap.TryGetValue(element, out var oldBox))
        {
            return false;
        }

        var slot = oldBox.Parent;
        if (slot is null)
        {
            return false; // the root element — full rebuild is simpler
        }

        // Entries can name boxes of replaced or refused subtrees.
        var index = slot.Children.IndexOf(oldBox);
        if (index < 0 || !IsAttached(slot))
        {
            return false;
        }

        var builder = new BoxTreeBuilder(_style, _images, nowMs, _elementMap, _textMap);
        var newBox = builder.RebuildElementSubtree(element, slot.Style, BoxTreeBuilder.EstablishesFlexOrGridItems(slot.Style), styles);
        if (newBox is null)
        {
            return false;
        }

        _countersInUse |= builder.CountersRead;
        _needsRecount = true;

        if (newBox.Kind != oldBox.Kind || BlockLayout.IsFloat(newBox.Style) != BlockLayout.IsFloat(oldBox.Style))
        {
            // A level change buckets the parent's children again, and so does
            // a float change: a float joins the inline content around it.
            var parentBox = slot.Kind == BoxKind.AnonymousBlock ? slot.Parent : slot;
            if (parentBox is null || !builder.SpliceLevelChange(parentBox, oldBox, newBox, styles))
            {
                return false;
            }

            MarkDirtyPath(newBox);
            return true;
        }

        newBox.Parent = slot;
        slot.Children[index] = newBox;
        oldBox.Parent = null; // detach, so IsAttached sees replaced subtrees as dead
        MarkDirtyPath(newBox);
        return true;
    }

    /// <summary>Mark <paramref name="box"/> and every ancestor up to the root as
    /// subtree-dirty, so the block pass recomputes the whole root-to-change path
    /// while reusing the clean subtrees that hang off it.</summary>
    private static void MarkDirtyPath(Box.Box box)
    {
        for (Box.Box? b = box; b is not null; b = b.Parent)
        {
            b.SubtreeDirty = true;
        }
    }
}

internal static partial class LayoutSessionLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "incremental layout diverged from full rebuild: {Divergence}")]
    public static partial void IncrementalDivergence(ILogger logger, string divergence);
}
