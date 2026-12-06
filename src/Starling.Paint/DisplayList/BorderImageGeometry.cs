// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Css.Values;
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>
/// The nine regions of a border image, their slices and tiling
/// (CSS Backgrounds 3 §6.6, "Drawing the Border Image").
/// </summary>
internal static class BorderImageGeometry
{
    /// <summary>
    /// The border image area, the image size and the regions to paint.
    /// <paramref name="borderBox"/> and <paramref name="border"/> are in page
    /// CSS px; <paramref name="natural"/> is the image's natural size in CSS
    /// px, which the default sizing algorithm completes from the border image
    /// area.
    /// </summary>
    public static (Rect Area, double ImageWidth, double ImageHeight, List<BorderImageRegion> Regions) Layout(
        BorderImage image, Rect borderBox, Edges border, NaturalSize natural)
    {
        // §6.4: outsets extend the border image area past the border box.
        var outset = image.Outset;
        var oTop = outset.Top.Resolve(border.Top);
        var oRight = outset.Right.Resolve(border.Right);
        var oBottom = outset.Bottom.Resolve(border.Bottom);
        var oLeft = outset.Left.Resolve(border.Left);
        var area = new Rect(
            borderBox.X - oLeft,
            borderBox.Y - oTop,
            borderBox.Width + oLeft + oRight,
            borderBox.Height + oTop + oBottom);

        // [Spec] CSS Backgrounds 3 §6.2: the image takes the default object
        // size of the border image area.
        var (iw, ih) = BackgroundGeometry.DefaultSize(natural, area.Width, area.Height);
        var regions = new List<BorderImageRegion>(9);
        if (!(iw > 0) || !(ih > 0) || !(area.Width > 0) || !(area.Height > 0))
        {
            return (area, iw, ih, regions);
        }

        // §6.3: slices are clamped to the image.
        var slice = image.Slice.Sides;
        var sTop = Math.Min(slice.Top.Resolve(ih), ih);
        var sRight = Math.Min(slice.Right.Resolve(iw), iw);
        var sBottom = Math.Min(slice.Bottom.Resolve(ih), ih);
        var sLeft = Math.Min(slice.Left.Resolve(iw), iw);

        // §6.4: widths, scaled down together when opposite sides overlap.
        var width = image.Width;
        var wTop = width.Top.Resolve(border.Top, area.Height, sTop);
        var wRight = width.Right.Resolve(border.Right, area.Width, sRight);
        var wBottom = width.Bottom.Resolve(border.Bottom, area.Height, sBottom);
        var wLeft = width.Left.Resolve(border.Left, area.Width, sLeft);
        var f = Math.Min(Ratio(area.Width, wLeft + wRight), Ratio(area.Height, wTop + wBottom));
        if (f < 1)
        {
            wTop *= f;
            wRight *= f;
            wBottom *= f;
            wLeft *= f;
        }

        var x0 = area.X;
        var x1 = area.X + wLeft;
        var x2 = area.Right - wRight;
        var y0 = area.Y;
        var y1 = area.Y + wTop;
        var y2 = area.Bottom - wBottom;
        var middleWidth = x2 - x1;
        var middleHeight = y2 - y1;
        var sliceMiddleWidth = iw - sLeft - sRight;
        var sliceMiddleHeight = ih - sTop - sBottom;

        // §6.6 step 1: corners stretch into their regions.
        AddStretched(regions, new Rect(x0, y0, wLeft, wTop), new Rect(0, 0, sLeft, sTop));
        AddStretched(regions, new Rect(x2, y0, wRight, wTop), new Rect(iw - sRight, 0, sRight, sTop));
        AddStretched(regions, new Rect(x0, y2, wLeft, wBottom), new Rect(0, ih - sBottom, sLeft, sBottom));
        AddStretched(regions, new Rect(x2, y2, wRight, wBottom), new Rect(iw - sRight, ih - sBottom, sRight, sBottom));

        // §6.3: when the slices overlap, the edges and middle are empty.
        var hasHorizontalMiddle = sliceMiddleWidth > 0;
        var hasVerticalMiddle = sliceMiddleHeight > 0;
        var repeat = image.Repeat;
        var scaleTop = Ratio(wTop, sTop);
        var scaleBottom = Ratio(wBottom, sBottom);
        var scaleLeft = Ratio(wLeft, sLeft);
        var scaleRight = Ratio(wRight, sRight);

        // §6.6 step 2: an edge slice scales to its border width and keeps its
        // aspect ratio along the edge, then tiles per border-image-repeat.
        if (hasHorizontalMiddle)
        {
            AddEdge(regions, new Rect(x1, y0, middleWidth, wTop), new Rect(sLeft, 0, sliceMiddleWidth, sTop),
                Axis(repeat.Horizontal, x1, middleWidth, sliceMiddleWidth * scaleTop), Stretch(y0, wTop));
            AddEdge(regions, new Rect(x1, y2, middleWidth, wBottom), new Rect(sLeft, ih - sBottom, sliceMiddleWidth, sBottom),
                Axis(repeat.Horizontal, x1, middleWidth, sliceMiddleWidth * scaleBottom), Stretch(y2, wBottom));
        }

        if (hasVerticalMiddle)
        {
            AddEdge(regions, new Rect(x0, y1, wLeft, middleHeight), new Rect(0, sTop, sLeft, sliceMiddleHeight),
                Stretch(x0, wLeft), Axis(repeat.Vertical, y1, middleHeight, sliceMiddleHeight * scaleLeft));
            AddEdge(regions, new Rect(x2, y1, wRight, middleHeight), new Rect(iw - sRight, sTop, sRight, sliceMiddleHeight),
                Stretch(x2, wRight), Axis(repeat.Vertical, y1, middleHeight, sliceMiddleHeight * scaleRight));
        }

        // §6.6 step 3: the middle scales like the top (else bottom) edge
        // horizontally and the left (else right) edge vertically.
        if (image.Slice.Fill && hasHorizontalMiddle && hasVerticalMiddle)
        {
            var scaleX = Usable(scaleTop) ?? Usable(scaleBottom) ?? 1;
            var scaleY = Usable(scaleLeft) ?? Usable(scaleRight) ?? 1;
            AddEdge(regions, new Rect(x1, y1, middleWidth, middleHeight), new Rect(sLeft, sTop, sliceMiddleWidth, sliceMiddleHeight),
                Axis(repeat.Horizontal, x1, middleWidth, sliceMiddleWidth * scaleX),
                Axis(repeat.Vertical, y1, middleHeight, sliceMiddleHeight * scaleY));
        }

        return (area, iw, ih, regions);
    }

    private static void AddStretched(List<BorderImageRegion> regions, Rect area, Rect slice)
        => AddEdge(regions, area, slice, Stretch(area.X, area.Width), Stretch(area.Y, area.Height));

    private static void AddEdge(List<BorderImageRegion> regions, Rect area, Rect slice, BackgroundTileAxis? x, BackgroundTileAxis? y)
    {
        if (area.Width > 0 && area.Height > 0 && slice.Width > 0 && slice.Height > 0 && x is { } tx && y is { } ty)
        {
            regions.Add(new BorderImageRegion(area, slice, new BackgroundTiling(tx, ty)));
        }
    }

    private static BackgroundTileAxis? Stretch(double start, double length)
        => length > 0 && !double.IsInfinity(length) ? BackgroundTileAxis.Single(start, length) : null;

    /// <summary>[Spec] CSS Backgrounds 3 §6.5: the tiles of one slice along one axis of its region.</summary>
    private static BackgroundTileAxis? Axis(BorderImageRepeatStyle style, double start, double length, double tile)
    {
        if (!(length > 0))
        {
            return null;
        }

        if (style == BorderImageRepeatStyle.Stretch)
        {
            return BackgroundTileAxis.Single(start, length);
        }

        if (!(tile > 0) || double.IsInfinity(tile))
        {
            return null;
        }

        switch (style)
        {
            case BorderImageRepeatStyle.Repeat:
                // The tiles are centred in the region.
                return new BackgroundTileAxis(start + ((length - tile) / 2), tile, tile, repeats: true);
            case BorderImageRepeatStyle.Round:
                var rounded = length / Math.Max(1, Math.Round(length / tile, MidpointRounding.AwayFromZero));
                return new BackgroundTileAxis(start, rounded, rounded, repeats: true);
            default:
                // Space: whole tiles with equal gaps before, between and after them.
                var count = Math.Floor((length / tile) + 1e-9);
                if (count < 1)
                {
                    return null;
                }

                var gap = (length - (count * tile)) / (count + 1);
                return new BackgroundTileAxis(start + gap, tile, tile + gap, repeats: true);
        }
    }

    private static double Ratio(double a, double b) => b > 0 ? a / b : double.PositiveInfinity;

    private static double? Usable(double scale) => scale > 0 && !double.IsInfinity(scale) ? scale : null;
}
