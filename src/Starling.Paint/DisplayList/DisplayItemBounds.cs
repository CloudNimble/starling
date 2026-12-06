using Starling.Css.Transforms;
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>
/// Painted-extent (page-coord AABB) of a single <see cref="DisplayItem"/>, in the
/// item's own local space before any enclosing transform. Shadow bounds already include the blur /
/// spread / offset halo; text bounds cover the glyph run ascent + a small
/// descent. Bracket items (Push/Pop Transform/Clip) have no paint extent and
/// return false.
/// </summary>
internal static class DisplayItemBounds
{
    public static bool TryGet(DisplayItem item, out Rect bounds)
    {
        switch (item)
        {
            case FillRect f: bounds = f.Bounds; return true;
            case DrawBackgroundLayer layer: bounds = layer.PaintingArea; return true;
            case DrawBorderImage borderImage: bounds = borderImage.Bounds; return true;
            // Strokes are drawn centre-line on the rect path, so the painted
            // ring overhangs Bounds by half the pen width on every side.
            case StrokeRect s: bounds = InflateByPen(s.Bounds, s.Width); return true;
            case FillRoundedRect rf: bounds = rf.Bounds; return true;
            case StrokeRoundedRect rs: bounds = InflateByPen(rs.Bounds, rs.Width); return true;
            case DrawBoxShadow { Inset: true } ish:
                // Inner shadows are clipped to the padding box the item carries.
                bounds = ish.Bounds;
                return true;
            case DrawBoxShadow sh:
                // The painted shadow is the box grown by spread+blur, offset.
                var pad = sh.Spread + sh.Blur;
                bounds = new Rect(
                    sh.Bounds.X + sh.OffsetX - pad,
                    sh.Bounds.Y + sh.OffsetY - pad,
                    sh.Bounds.Width + 2 * pad,
                    sh.Bounds.Height + 2 * pad);
                return true;
            case DrawImage i: bounds = i.Bounds; return true;
            case DrawVectorImage v: bounds = v.Bounds; return true;
            // Per-side styled borders paint inside the border box (dots are
            // inset, the corner arc pen stays within the band).
            case DrawBorderSides bs: bounds = bs.Bounds; return true;
            case DrawText t:
                // Glyph run sits on the baseline; cover ascent above and a small
                // descent below so the AABB encloses the rasterized glyphs.
                bounds = new Rect(t.X, t.BaselineY - t.FontSize, EstimateTextWidth(t), t.FontSize * 1.3);
                return true;
            case DrawTextDecoration d:
                // Decoration lines span the full glyph box.
                bounds = new Rect(d.X, d.BaselineY - d.FontSize, d.Width, d.FontSize * 1.3);
                return true;
            case StrokeSegments seg:
                // Polyline AABB, inflated by half the pen width (round caps).
                var sminX = Math.Min(seg.X0, Math.Min(seg.X1, seg.X2));
                var sminY = Math.Min(seg.Y0, Math.Min(seg.Y1, seg.Y2));
                var smaxX = Math.Max(seg.X0, Math.Max(seg.X1, seg.X2));
                var smaxY = Math.Max(seg.Y0, Math.Max(seg.Y1, seg.Y2));
                bounds = InflateByPen(new Rect(sminX, sminY, smaxX - sminX, smaxY - sminY), seg.Width);
                return true;
            case DrawTextShadow s:
                // Offset + blurred copy of the glyph run.
                bounds = new Rect(
                    s.X + s.OffsetX - s.Blur,
                    s.BaselineY - s.FontSize + s.OffsetY - s.Blur,
                    EstimateShadowWidth(s) + 2 * s.Blur,
                    s.FontSize * 1.3 + 2 * s.Blur);
                return true;
            case PushFilter pf:
                // The filtered group can spill past the border box: the
                // Gaussian tail and a drop-shadow offset both paint outside it
                // (same reasoning as the outer DrawBoxShadow halo). Bracketed
                // content bounds are unioned separately by callers that walk
                // the items; this entry contributes the border box + halo.
                var halo = FilterFunction.HaloPadding(pf.Filters);
                bounds = new Rect(
                    pf.Bounds.X - halo,
                    pf.Bounds.Y - halo,
                    pf.Bounds.Width + 2 * halo,
                    pf.Bounds.Height + 2 * halo);
                return true;
            case PushPlane plane:
                // The projected border box. Bracketed content is unioned by
                // callers that walk the items.
                return TryProjectBounds(plane.Bounds, plane.Matrix, out bounds);
            case DrawBackdropFilter bf:
                // The filtered backdrop patch is clipped to the border box.
                bounds = bf.Bounds;
                return true;
            default:
                bounds = Rect.Empty;
                return false;
        }
    }

    /// <summary>
    /// The screen AABB of <paramref name="rect"/> on the plane
    /// <paramref name="matrix"/> maps. False when a corner lies behind the
    /// viewer, since the projection then has no finite bound.
    /// </summary>
    public static bool TryProjectBounds(Rect rect, in TransformMatrix matrix, out Rect bounds)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        for (var corner = 0; corner < 4; corner++)
        {
            var x = (corner & 1) == 0 ? rect.X : rect.X + rect.Width;
            var y = (corner & 2) == 0 ? rect.Y : rect.Y + rect.Height;
            var (px, py, w) = matrix.ProjectPoint(x, y);
            if (w <= 0 || !double.IsFinite(px) || !double.IsFinite(py))
            {
                bounds = Rect.Empty;
                return false;
            }

            minX = Math.Min(minX, px);
            minY = Math.Min(minY, py);
            maxX = Math.Max(maxX, px);
            maxY = Math.Max(maxY, py);
        }

        bounds = new Rect(minX, minY, maxX - minX, maxY - minY);
        return true;
    }

    private static Rect InflateByPen(Rect r, double penWidth)
    {
        var half = penWidth / 2;
        return new Rect(r.X - half, r.Y - half, r.Width + penWidth, r.Height + penWidth);
    }

    private static double EstimateTextWidth(DrawText t)
        => t.Shaped is { } run && run.Advance > 0 ? run.Advance : t.Text.Length * t.FontSize * 0.6;

    private static double EstimateShadowWidth(DrawTextShadow s)
        => s.Shaped is { } run && run.Advance > 0 ? run.Advance : s.Text.Length * s.FontSize * 0.6;
}
