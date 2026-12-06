// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Dom;
using Starling.Layout.Box;
using Starling.Layout.Compositor;
using Starling.Layout.Scroll;
using Starling.Paint.Svg;

namespace Starling.Engine;

/// <summary>
/// The element a box hit targets. An inline <c>&lt;svg&gt;</c> is one
/// replaced box, so a hit on it continues to the shape under the point.
/// </summary>
internal static class InlineSvgHitTest
{
    /// <summary>
    /// The element of the nearest box at or above <paramref name="hit"/>; for
    /// an inline svg, the svg child under the viewport point
    /// <paramref name="viewportX"/>, <paramref name="viewportY"/> when one is hit.
    /// </summary>
    public static Element? Target(Box? hit, double viewportX, double viewportY, Func<Box, ComputedStyle?> styleOf, ScrollStateStore? scroll)
    {
        for (var box = hit; box is not null; box = box.Parent)
        {
            if (box.BackdropOf is { } owner)
            {
                return owner;
            }

            if (box.Element is not { } element)
            {
                continue;
            }

            if (!IsInlineSvg(box, element) || element.OwnerDocument is not { } document)
            {
                return element;
            }

            var map = BoxCoordinates.Map(box, ancestor: null, new TransformInputs(styleOf, scroll is null ? null : scroll.GetOffset), scroll);
            if (!map.TryMapBack(viewportX, viewportY, out var localX, out var localY))
            {
                return element;
            }

            var (x, y, width, height) = ContentBox(box);
            return InlineSvgScene.For(document).HitTest(element, localX - x, localY - y, width, height) ?? element;
        }

        return null;
    }

    /// <summary>
    /// The svg children under the viewport point in the inline svg of
    /// <paramref name="box"/>, topmost first; empty for any other box.
    /// </summary>
    public static IReadOnlyList<Element> Shapes(Box box, double viewportX, double viewportY, Func<Box, ComputedStyle?> styleOf, ScrollStateStore? scroll)
    {
        if (box.Element is not { } element || !IsInlineSvg(box, element) || element.OwnerDocument is not { } document)
        {
            return [];
        }

        var map = BoxCoordinates.Map(box, ancestor: null, new TransformInputs(styleOf, scroll is null ? null : scroll.GetOffset), scroll);
        if (!map.TryMapBack(viewportX, viewportY, out var localX, out var localY))
        {
            return [];
        }

        var (x, y, width, height) = ContentBox(box);
        return InlineSvgScene.For(document).HitTestAll(element, localX - x, localY - y, width, height);
    }

    /// <summary>The content box of <paramref name="box"/>, relative to its border-box origin.</summary>
    public static (double X, double Y, double Width, double Height) ContentBox(Box box)
    {
        var x = box.Border.Left + box.Padding.Left;
        var y = box.Border.Top + box.Padding.Top;
        return (x, y,
            Math.Max(0, box.Frame.Width - x - box.Border.Right - box.Padding.Right),
            Math.Max(0, box.Frame.Height - y - box.Border.Bottom - box.Padding.Bottom));
    }

    /// <summary>True for the replaced box of an outermost inline svg.</summary>
    public static bool IsInlineSvg(Box box, Element element)
        => box.Kind is BoxKind.Replaced
           && element.Namespace == Dom.Svg.SvgElement.SvgNamespace
           && element.LocalName == "svg";
}
