// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;

namespace Starling.Css.Transforms;

/// <summary>
/// Resolves a computed <c>transform-origin</c> or <c>perspective-origin</c>
/// to an offset within a reference box. HTML boxes and SVG elements share it.
/// </summary>
public static class TransformOrigin
{
    /// <summary>
    /// The origin as an offset from the reference box's top-left corner, in
    /// px. Keyword pairs accept either axis order, a single value centres the
    /// other axis, and a third value is the z offset. The initial value and
    /// anything unrecognised resolve to the centre.
    /// </summary>
    public static (double X, double Y, double Z) Resolve(CssValue? value, double width, double height)
    {
        if (value is CssValueList list && list.Values.Count > 0)
        {
            CssValue? xv = list.Values[0];
            CssValue? yv = list.Values.Count > 1 ? list.Values[1] : null;
            var z = list.Values.Count > 2 && list.Values[2] is CssLength zl ? TransformContext.ToPx(zl) : 0;
            if (IsVerticalKeyword(xv) || IsHorizontalKeyword(yv))
            {
                (xv, yv) = (yv, xv);
            }

            return (ResolveAxis(xv, width), ResolveAxis(yv, height), z);
        }

        if (IsVerticalKeyword(value))
        {
            return (width * 0.5, ResolveAxis(value, height), 0);
        }

        return (ResolveAxis(value, width), height * 0.5, 0);
    }

    private static bool IsVerticalKeyword(CssValue? value)
        => value is CssKeyword { Name: "top" or "bottom" };

    private static bool IsHorizontalKeyword(CssValue? value)
        => value is CssKeyword { Name: "left" or "right" };

    private static double ResolveAxis(CssValue? value, double size)
        => value switch
        {
            CssLength length => TransformContext.ToPx(length),
            CssPercentage percentage => size * percentage.Value / 100d,
            CssCalc calc => TransformContext.ResolveCalc(calc, size),
            CssNumber number => number.Value,
            CssKeyword { Name: "left" or "top" } => 0,
            CssKeyword { Name: "right" or "bottom" } => size,
            _ => size * 0.5,
        };
}
