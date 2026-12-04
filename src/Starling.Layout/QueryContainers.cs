// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Layout.Block;
using Starling.Layout.Box;

namespace Starling.Layout;

/// <summary>
/// Feeds laid-out query-container sizes back into the cascade for <c>cq*</c>
/// units and <c>@container</c> size queries (CSS Containment 3 §5, CSS Values 4
/// §6.1.3). A container's size is known only after layout, so a document with
/// size containers is styled and laid out again with the measured sizes.
/// </summary>
internal static class QueryContainers
{
    // Each pass can settle one more level of containers whose own size depends
    // on an outer container's units. Deeper chains keep the last measured sizes.
    private const int MaxPasses = 4;

    // The sizes the last layout of each document converged on. Script-forced
    // layouts rebuild the document many times with the same container sizes.
    private static readonly ConditionalWeakTable<Document, Dictionary<Element, QueryContainer>> s_converged = new();

    /// <summary>Run <paramref name="layoutPass"/> (style, box tree, layout) until the
    /// measured container sizes match the sizes it was styled with. The first pass
    /// uses the sizes the last layout of <paramref name="document"/> converged on;
    /// it ends the loop only if layout measures those sizes again. Each later pass
    /// gets the previous pass's styles, minus those that read a container size the
    /// new measurements change and their descendants. A pass in which no style
    /// would change is skipped. Leaves <see cref="StyleEngine.ContainerSizeLookup"/>
    /// set to the final sizes.</summary>
    /// <remarks>Size containment keeps a container's size independent of its
    /// content, so the sizes form layers that settle in one order and a verified
    /// start returns the sizes a layout without one converges on.</remarks>
    public static BlockBox Layout(Document document, StyleEngine style, Func<CascadeCache, BlockBox> layoutPass)
    {
        var reads = NewReads();
        style.ContainerSizeReads = reads;
        var cache = new CascadeCache();
        s_converged.TryGetValue(document, out var used);
        style.ContainerSizeLookup = used is null ? null : Lookup(used);
        var converged = false;
        try
        {
            var root = layoutPass(cache);
            for (var pass = 1; pass < MaxPasses; pass++)
            {
                var measured = Measure(root);
                if (measured.Count == 0 && used is null)
                {
                    break;
                }

                if (used is not null && SameSizes(used, measured))
                {
                    converged = true;
                    break;
                }

                used = measured;
                style.ContainerSizeLookup = Lookup(measured);
                if (!Invalidate(style, cache, ref reads))
                {
                    converged = true;
                    break;
                }

                style.ContainerSizeReads = reads;
                root = layoutPass(cache);
            }

            if (converged && used is not null)
            {
                s_converged.AddOrUpdate(document, used);
            }
            else
            {
                s_converged.Remove(document);
            }

            return root;
        }
        finally
        {
            style.ContainerSizeReads = null;
        }
    }

    private static Func<Element, QueryContainer?> Lookup(Dictionary<Element, QueryContainer> sizes)
        => el => sizes.TryGetValue(el, out var size) ? size : null;

    private static bool ReadsChanged(StyleEngine style, Element element, IReadOnlyList<ContainerRead> reads)
    {
        foreach (var read in reads)
        {
            if (style.ContainerSizeFor(element, read.Name) != (read.Width, read.Height))
            {
                return true;
            }
        }

        return false;
    }

    private static ConcurrentDictionary<ComputedStyle, (Element Element, IReadOnlyList<ContainerRead> Reads)> NewReads()
        => new(ReferenceEqualityComparer.Instance);

    // Removes from cache every style that reads a container size the current
    // lookup changes, with the styles of its element's descendants, which inherit
    // from it. Returns false when no style, cached or not, would change: the next
    // pass would then repeat this one. reads keeps the entries of the styles that
    // stay cached.
    private static bool Invalidate(
        StyleEngine style,
        CascadeCache cache,
        ref ConcurrentDictionary<ComputedStyle, (Element Element, IReadOnlyList<ContainerRead> Reads)> reads)
    {
        var changed = false;
        foreach (var (_, read) in reads)
        {
            if (ReadsChanged(style, read.Element, read.Reads))
            {
                changed = true;
                break;
            }
        }

        // A shared style can serve an element under another container, so each
        // cached element checks its own container against the size its style read.
        var stale = new List<Element>();
        foreach (var (element, computed) in cache.ElementEntries)
        {
            if (reads.TryGetValue(computed, out var read)
                && ReadsChanged(style, element, read.Reads))
            {
                stale.Add(element);
            }
        }

        if (!changed && stale.Count == 0)
        {
            return false;
        }

        foreach (var element in stale)
        {
            RemoveSubtree(cache, element);
        }

        // Sharing entries may hold removed styles; the next pass rebuilds them.
        cache.ClearShared();
        var kept = NewReads();
        foreach (var (_, computed) in cache.ElementEntries)
        {
            if (reads.TryGetValue(computed, out var read))
            {
                kept.TryAdd(computed, read);
            }
        }

        reads = kept;
        return true;
    }

    // Evicts root and every element whose style inherits through it.
    private static void RemoveSubtree(CascadeCache cache, Element root)
    {
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            cache.Remove(element);
            foreach (var child in FlatTree.Children(element))
            {
                if (child is Element el)
                {
                    stack.Push(el);
                }
            }

            if (element.ShadowRoot is null)
            {
                continue;
            }

            // A host child that no slot takes is outside the flat tree, but
            // its style still inherits from the host.
            for (var child = element.FirstChild; child is not null; child = child.NextSibling)
            {
                if (child is Element el && ReferenceEquals(FlatTree.InheritanceParent(el), element))
                {
                    stack.Push(el);
                }
            }
        }
    }

    private static Dictionary<Element, QueryContainer> Measure(BlockBox root)
    {
        var sizes = new Dictionary<Element, QueryContainer>();
        var stack = new Stack<Box.Box>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var box = stack.Pop();
            foreach (var child in box.Children)
            {
                stack.Push(child);
            }

            // A box that size containment does not apply to, such as a
            // non-atomic inline or a table cell, is not an eligible query container.
            if (box.Element is not { } element || !IntrinsicSizes.ContainmentApplies(box) || box.Style is not { } s
                || s.Get(PropertyId.ContainerType) is not CssKeyword { Name: var type }
                || (type != "size" && type != "inline-size"))
            {
                continue;
            }

            var width = box.Frame.Width - box.Padding.Horizontal - box.Border.Horizontal;
            var height = box.Frame.Height - box.Padding.Vertical - box.Border.Vertical;
            var names = ContainerNames(s.Get(PropertyId.ContainerName));
            if (type == "size")
            {
                sizes.TryAdd(element, new QueryContainer(width, height) { Names = names });
            }
            else if (s.Get(PropertyId.WritingMode) is CssKeyword { Name: "horizontal-tb" })
            {
                sizes.TryAdd(element, new QueryContainer(width, null) { Names = names });
            }
        }

        return sizes;
    }

    // CSS Containment 3 §4.2: none | <custom-ident>+, compared as written.
    private static IReadOnlyList<string> ContainerNames(CssValue value) => value switch
    {
        CssKeyword { Name: "none" } => [],
        CssKeyword k => [k.Ident],
        CssValueList list => [.. list.Values.OfType<CssKeyword>().Select(k => k.Ident)],
        _ => [],
    };

    private static bool SameSizes(
        Dictionary<Element, QueryContainer> a,
        Dictionary<Element, QueryContainer> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var (element, size) in a)
        {
            if (!b.TryGetValue(element, out var other)
                || other.Width != size.Width
                || other.Height != size.Height
                || !other.Names.SequenceEqual(size.Names, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
