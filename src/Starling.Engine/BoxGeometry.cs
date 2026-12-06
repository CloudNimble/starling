// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Inline;
using Starling.Layout.Scroll;

namespace Starling.Engine;

/// <summary>
/// A point in the unscrolled layout, in CSS px from the initial containing
/// block: every scroll offset is zero and sticky shifts apply. The offset
/// metrics measure in this space because scrolling does not change them.
/// </summary>
internal readonly record struct LayoutPoint(double X, double Y);

/// <summary>
/// Maps boxes of the laid-out tree to the coordinate spaces script reads:
/// <see cref="ViewportRect"/> for client rects and <see cref="LayoutPoint"/>
/// for offset metrics. The walks are proportional to the box's depth and
/// allocate nothing.
/// </summary>
internal sealed class BoxGeometry(ScrollStateStore? scrollState)
{
    /// <summary>Maps <paramref name="local"/>, a rect relative to the border-box
    /// origin of <paramref name="box"/>, to the viewport. Each scroll container
    /// between the box and the root subtracts its scroll offset, and the root
    /// scroller does too unless a <c>position: fixed</c> box anchors the chain
    /// to the viewport. Overflow does not clip the result.</summary>
    public ViewportRect ToViewport(Box box, Rect local)
    {
        var x = local.X;
        var y = local.Y;
        var fixedToViewport = Accumulate(box, ref x, ref y, scrolled: true);
        if (!fixedToViewport && scrollState is not null)
        {
            var root = scrollState.Root;
            x -= root.OffsetX;
            y -= root.OffsetY;
        }

        return new ViewportRect(x, y, local.Width, local.Height);
    }

    /// <summary>The point at <paramref name="localX"/>, <paramref name="localY"/>
    /// from the border-box origin of <paramref name="box"/>, in the unscrolled layout.</summary>
    public LayoutPoint ToLayout(Box box, double localX, double localY)
    {
        Accumulate(box, ref localX, ref localY, scrolled: false);
        return new LayoutPoint(localX, localY);
    }

    /// <summary>
    /// Walks from <paramref name="box"/> to the root, moving a point from the
    /// box's border-box space into the root's. Returns true when the walk passed
    /// a box anchored to the viewport. With <paramref name="scrolled"/>, the
    /// scroll offsets of the containers below that anchor apply.
    /// </summary>
    private bool Accumulate(Box box, ref double x, ref double y, bool scrolled)
    {
        var sticky = scrollState is { HasStickyEntries: true } ? scrollState : null;
        var fixedToViewport = false;
        for (var current = box; ;)
        {
            // The point is in current's border-box space here. A per-box
            // transform maps it at this step, before the frame offset.
            x += current.Frame.X;
            y += current.Frame.Y;

            // A stuck box reports its stuck position, as it paints.
            if (sticky is not null && current.Element is { } element)
            {
                var (sx, sy) = sticky.GetStickyShift(element);
                x += sx;
                y += sy;
            }

            fixedToViewport |= current.FixedToViewport;
            if (current.Parent is not { } parent)
            {
                return fixedToViewport;
            }

            x += parent.Border.Left + parent.Padding.Left;
            y += parent.Border.Top + parent.Padding.Top;
            if (scrolled && !fixedToViewport && scrollState is not null && parent.Element is { } scroller)
            {
                var (ox, oy) = scrollState.GetOffset(scroller);
                x -= ox;
                y -= oy;
            }

            current = parent;
        }
    }

    /// <summary>
    /// Appends the border box of each fragment of <paramref name="box"/>,
    /// relative to its border-box origin: one per line for a
    /// <c>display: inline</c> box, else the frame. An inline box with no
    /// rendered content appends one empty rect at its frame origin.
    /// </summary>
    public static void AppendFragments(Box box, List<Rect> fragments)
    {
        if (box is InlineBox inline && InlineBoxFragments.IsFragmented(inline, out var metrics))
        {
            var count = fragments.Count;
            InlineBoxFragments.CollectBorderBoxes(inline, metrics, fragments);
            if (fragments.Count == count)
            {
                fragments.Add(default);
            }

            return;
        }

        fragments.Add(new Rect(0, 0, box.Frame.Width, box.Frame.Height));
    }
}
