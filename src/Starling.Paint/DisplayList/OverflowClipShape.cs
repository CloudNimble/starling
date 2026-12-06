// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Compositor;

namespace Starling.Paint.DisplayList;

/// <summary>The shape a box that clips its overflow clips its content to, shared by paint and hit testing.</summary>
public static class OverflowClipShape
{
    /// <summary>
    /// The clip of <paramref name="box"/>, whose border box is at
    /// (<paramref name="frameX"/>, <paramref name="frameY"/>). Overflow that
    /// hides or scrolls clips to the border box rounded by the border radii.
    /// <c>overflow: clip</c> clips at its <see cref="OverflowClipEdge"/>, on
    /// its clipped axes only. With both axes clipped, its corners follow the
    /// border radii moved to the reference box, then outset by the margin
    /// (CSS Backgrounds 3 §5.2, CSS Overflow 4 §3.2).
    /// </summary>
    public static (Rect Bounds, CornerRadii Radii) Of(Box box, ComputedStyle style, double frameX, double frameY)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(style);
        var border = new Rect(frameX, frameY, box.Frame.Width, box.Frame.Height);
        var radii = CornerRadii.FromStyle(style, border.Width, border.Height);
        if (OverflowClipEdge.Of(box, style, frameX, frameY) is not { } edge)
        {
            return (border, radii);
        }

        if (!edge.ClipsX || !edge.ClipsY || radii.IsZero)
        {
            return (edge.ToRect(), CornerRadii.None);
        }

        double left = 0, top = 0, right = 0, bottom = 0;
        if (edge.Reference is not OverflowClipBox.BorderBox)
        {
            (left, top, right, bottom) = (box.Border.Left, box.Border.Top, box.Border.Right, box.Border.Bottom);
        }

        if (edge.Reference is OverflowClipBox.ContentBox)
        {
            left += box.Padding.Left;
            top += box.Padding.Top;
            right += box.Padding.Right;
            bottom += box.Padding.Bottom;
        }

        var margin = edge.Margin;
        double Adjust(double radius, double inset)
        {
            var inner = Math.Max(0, radius - inset);
            return inner > 0 ? inner + margin : 0;
        }

        return (edge.ToRect(), new CornerRadii(
            Adjust(radii.TopLeftX, left), Adjust(radii.TopLeftY, top),
            Adjust(radii.TopRightX, right), Adjust(radii.TopRightY, top),
            Adjust(radii.BottomRightX, right), Adjust(radii.BottomRightY, bottom),
            Adjust(radii.BottomLeftX, left), Adjust(radii.BottomLeftY, bottom)));
    }
}
