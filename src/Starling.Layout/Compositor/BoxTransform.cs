// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Layout.Block;

namespace Starling.Layout.Compositor;

/// <summary>
/// The document-space matrix of a box's CSS <c>transform</c> about its
/// <c>transform-origin</c> (CSS Transforms 1 §6.1 and §6.2).
/// </summary>
/// <remarks>
/// Must produce the same matrix as <c>DisplayListBuilder.TryGetTransformMatrix</c>,
/// so hit testing maps a point through exactly the transform the painter applied.
/// </remarks>
public static class BoxTransform
{
    /// <summary>
    /// Returns <c>T(+origin) × M × T(-origin)</c> for <paramref name="box"/>
    /// whose border box starts at (<paramref name="frameX"/>,
    /// <paramref name="frameY"/>), or null when no transform applies: no style,
    /// <c>none</c>, an identity matrix, or a box with no width and no height.
    /// </summary>
    public static Matrix2D? TryGetMatrix(Box.Box box, ComputedStyle? style, double frameX, double frameY)
    {
        ArgumentNullException.ThrowIfNull(box);
        if (box.Frame.Width <= 0 && box.Frame.Height <= 0)
        {
            return null;
        }

        var raw = style?.Get(PropertyId.Transform);
        if (raw is null or CssKeyword { Name: "none" })
        {
            return null;
        }

        var transform = CssTransformParser.Parse(raw);
        if (transform.IsNone)
        {
            return null;
        }

        var local = transform.ToMatrix(box.Frame.Width, box.Frame.Height);
        if (local.IsIdentity)
        {
            return null;
        }

        var (originOffsetX, originOffsetY) = ResolveOrigin(
            style!.Get(PropertyId.TransformOrigin), box.Frame.Width, box.Frame.Height);
        var originX = frameX + originOffsetX;
        var originY = frameY + originOffsetY;
        return Matrix2D.Translate(originX, originY).Multiply(local).Multiply(Matrix2D.Translate(-originX, -originY));
    }

    /// <summary>
    /// Resolves <c>transform-origin</c> to an offset from the border box's
    /// top-left. Keyword pairs accept either axis order, a single value
    /// centres the other axis, and the Z component is ignored. The initial
    /// value and anything unrecognised resolve to the centre.
    /// </summary>
    private static (double X, double Y) ResolveOrigin(CssValue? value, double width, double height)
    {
        if (value is CssValueList list && list.Values.Count > 0)
        {
            CssValue? xv = list.Values[0];
            CssValue? yv = list.Values.Count > 1 ? list.Values[1] : null;
            if (IsVerticalKeyword(xv) || IsHorizontalKeyword(yv))
            {
                (xv, yv) = (yv, xv);
            }

            return (ResolveAxis(xv, width), ResolveAxis(yv, height));
        }

        if (IsVerticalKeyword(value))
        {
            return (width * 0.5, ResolveAxis(value, height));
        }

        return (ResolveAxis(value, width), height * 0.5);
    }

    private static bool IsVerticalKeyword(CssValue? value)
        => value is CssKeyword { Name: "top" or "bottom" };

    private static bool IsHorizontalKeyword(CssValue? value)
        => value is CssKeyword { Name: "left" or "right" };

    private static double ResolveAxis(CssValue? value, double size)
        => value switch
        {
            CssLength len => BlockLayout.ToPx(len),
            CssPercentage pct => size * pct.Value / 100d,
            CssNumber n => n.Value,
            CssKeyword { Name: "left" or "top" } => 0,
            CssKeyword { Name: "right" or "bottom" } => size,
            _ => size * 0.5,
        };
}
