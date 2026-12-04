// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class RangeBindings
{
    private static partial JsValue RangeGetClientRects(JsRealm realm, DomRange self, JsObject wrapper)
    {
        var rects = ClientRects(WindowBinding.LayoutHostForRealm(realm), self);
        var items = new JsValue[rects.Count];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = JsValue.Object(NodeBindings.BuildDomRect(realm, rects[i]));
        }

        return NodeBindings.MakeArray(realm, items);
    }

    // CSSOM View §9: the union skips rects with a zero width or height unless
    // every rect has one, in which case the first rect is the answer.
    private static partial JsValue RangeGetBoundingClientRect(JsRealm realm, DomRange self, JsObject wrapper)
    {
        var rects = ClientRects(WindowBinding.LayoutHostForRealm(realm), self);
        LayoutRect? union = null;
        foreach (var rect in rects)
        {
            if (rect.Width == 0 || rect.Height == 0)
            {
                continue;
            }

            union = union is { } u
                ? FromEdges(Math.Min(u.Left, rect.Left), Math.Min(u.Top, rect.Top), Math.Max(u.Right, rect.Right), Math.Max(u.Bottom, rect.Bottom))
                : rect;
        }

        var bounds = union ?? (rects.Count > 0 ? rects[0] : default);
        return JsValue.Object(NodeBindings.BuildDomRect(realm, bounds));
    }

    private static LayoutRect FromEdges(double left, double top, double right, double bottom) =>
        new(left, top, right - left, bottom - top);

    /// <summary>CSSOM View §9 <c>Range.getClientRects</c>: in content order,
    /// the border boxes of each selected element whose parent is not selected,
    /// and the line rects of each selected or partially selected text node.
    /// A partially selected text node contributes all of its line rects,
    /// because layout does not record where its characters fall.</summary>
    private static List<LayoutRect> ClientRects(ILayoutHost? host, DomRange range)
    {
        var rects = new List<LayoutRect>();
        if (host is null || !range.StartContainer.IsConnected)
        {
            return rects;
        }

        var ancestor = range.CommonAncestorContainer;
        if (ancestor is Text text)
        {
            rects.AddRange(host.GetTextClientRects(text));
        }
        else
        {
            Collect(host, range, ancestor, selected: false, rects);
        }

        return rects;
    }

    private static void Collect(ILayoutHost host, DomRange range, Node parent, bool selected, List<LayoutRect> rects)
    {
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            var childSelected = selected || range.IsContainedInRange(child);
            if (child is Text text)
            {
                if (childSelected || ReferenceEquals(text, range.StartContainer) || ReferenceEquals(text, range.EndContainer))
                {
                    rects.AddRange(host.GetTextClientRects(text));
                }

                continue;
            }

            if (childSelected && !selected && child is Element element && host.TryGetBoundingClientRect(element, out var rect))
            {
                rects.Add(rect);
            }

            // Only a selected node or an ancestor of a boundary can hold selected nodes.
            if (childSelected || child.Contains(range.StartContainer) || child.Contains(range.EndContainer))
            {
                Collect(host, range, child, childSelected, rects);
            }
        }
    }
}
