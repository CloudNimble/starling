// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

public enum ScrollAlign
{
    Start, Center, End, Nearest
}

public static class ElementScrolling
{
    public static bool IsDocumentScroller(Element element) => ReferenceEquals(element.OwnerDocument?.DocumentElement, element);

    public static double ReadOffset(ILayoutHost? host, Element element, bool vertical)
    {
        if (host is null)
        {
            return 0;
        }

        var metrics = IsDocumentScroller(element) ? host.GetRootScrollMetrics()
            : host.TryGetScrollMetrics(element, out var box) ? box : default;
        return vertical ? metrics.ScrollTop : metrics.ScrollLeft;
    }

    public static void WriteOffset(ILayoutHost? host, Element element, bool vertical, double value)
    {
        if (host is null)
        {
            return;
        }

        value = double.IsFinite(value) ? value : 0;
        if (IsDocumentScroller(element))
        {
            var metrics = host.GetRootScrollMetrics();
            host.SetRootScrollOffset(vertical ? metrics.ScrollLeft : value, vertical ? value : metrics.ScrollTop);
        }
        else if (host.TryGetScrollMetrics(element, out var box))
        {
            host.SetScrollOffset(element, vertical ? box.ScrollLeft : value, vertical ? value : box.ScrollTop);
        }
    }

    public static double Size(ILayoutHost? host, Element element, bool vertical)
    {
        if (host is null)
        {
            return 0;
        }

        if (IsDocumentScroller(element))
        {
            var root = host.GetRootScrollMetrics();
            var size = vertical ? root.ScrollHeight : root.ScrollWidth;
            if (size > 0)
            {
                return size;
            }
        }
        else if (host.TryGetScrollMetrics(element, out var box))
        {
            return vertical ? box.ScrollHeight : box.ScrollWidth;
        }

        return host.TryGetOffsetMetrics(element, out var offsets) ? (vertical ? offsets.OffsetHeight : offsets.OffsetWidth) : 0;
    }

    public static void IntoView(ILayoutHost host, Element e, ScrollAlign blockAlign, ScrollAlign inlineAlign)
    {
        if (!host.TryGetBoundingClientRect(e, out var target))
        {
            return;
        }

        // Host rects are document-space at scroll zero, so the target's
        // *visual* position at each level is its layout rect minus the
        // (clamped, read-back) offsets of the scrollers already adjusted
        // further in. Walk inside-out so each level sees the inner result.
        double accX = 0, accY = 0;
        for (var p = e.ParentElement; p is not null; p = p.ParentElement)
        {
            if (IsDocumentScroller(p))
            {
                break; // the viewport leg below owns the root
            }

            if (!host.TryGetScrollMetrics(p, out var m))
            {
                continue;
            }

            if (!host.TryGetBoundingClientRect(p, out var box))
            {
                continue;
            }
            // Target in the scroller's scroll-origin (padding-box) space.
            var elemX = target.X - accX - (box.X + m.ClientLeft);
            var elemY = target.Y - accY - (box.Y + m.ClientTop);
            var nx = ResolveScrollAlign(inlineAlign, m.ScrollLeft, elemX, target.Width, m.ClientWidth);
            var ny = ResolveScrollAlign(blockAlign, m.ScrollTop, elemY, target.Height, m.ClientHeight);
            host.SetScrollOffset(p, nx, ny);
            if (host.TryGetScrollMetrics(p, out var after))
            {
                accX += after.ScrollLeft;
                accY += after.ScrollTop;
            }
        }

        // The document scroller (viewport) is the outermost scrolling box;
        // its scroll origin is the document origin.
        var root = host.GetRootScrollMetrics();
        if (root.ClientWidth > 0 || root.ClientHeight > 0)
        {
            var vx = target.X - accX;
            var vy = target.Y - accY;
            var nx = ResolveScrollAlign(inlineAlign, root.ScrollLeft, vx, target.Width, root.ClientWidth);
            var ny = ResolveScrollAlign(blockAlign, root.ScrollTop, vy, target.Height, root.ClientHeight);
            host.SetRootScrollOffset(nx, ny);
        }
    }

    private static double ResolveScrollAlign(ScrollAlign align, double current, double pos, double size, double port)
    {
        switch (align)
        {
            case ScrollAlign.Start:
                return pos;
            case ScrollAlign.End:
                return pos + size - port;
            case ScrollAlign.Center:
                return pos + (size - port) / 2;
            default:
                // nearest: fully visible (or spanning the whole port) keeps
                // the current offset; otherwise align the closer edge, with
                // the spec's larger-than-port edge flip.
                var startOut = pos < current;
                var endOut = pos + size > current + port;
                if (startOut == endOut)
                {
                    return current;
                }

                if ((startOut && size <= port) || (endOut && size > port))
                {
                    return pos;
                }

                return pos + size - port;
        }
    }
}
