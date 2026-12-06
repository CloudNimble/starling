// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using Starling.Css.Parser;
using Starling.Css.Svg;
using Starling.Css.Transforms;
using Starling.Css.Values;

namespace Starling.Paint.Svg;

/// <summary>
/// CSS Transforms 1 §7 for SVG elements: the <c>transform</c> attribute and
/// the CSS <c>transform</c> property both become a <see cref="TransformMatrix"/>
/// about <c>transform-origin</c> within the <c>transform-box</c>.
/// </summary>
internal static class SvgElementTransform
{
    /// <summary>
    /// The <c>transform</c> attribute in the SVG transform-list grammar that
    /// the SVG DOM parses. An invalid list is in error and applies no transform.
    /// </summary>
    public static TransformMatrix ParseAttribute(string? text)
    {
        var matrix = TransformMatrix.Identity;
        if (SvgTransformList.ParseTransformList(text) is not { } list)
        {
            return matrix;
        }

        foreach (var function in list)
        {
            matrix = matrix.Multiply(TransformMatrix.FromAffine(function.A, function.B, function.C, function.D, function.E, function.F));
        }

        return matrix;
    }

    /// <summary>A CSS declaration value, or null when the text is absent.</summary>
    public static CssValue? ParseValue(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : CssValueParser.Parse(new CssParser(text).ParseComponentValueList());

    /// <summary>
    /// <paramref name="local"/> applied about the origin at
    /// (<paramref name="originX"/>, <paramref name="originY"/>), as a
    /// row-vector matrix for the rasterizer. A 3D matrix flattens onto the plane.
    /// </summary>
    public static Matrix3x2 About(in TransformMatrix local, double originX, double originY)
    {
        var affine = local.About(originX, originY).ToAffineOnPlane();
        return new Matrix3x2((float)affine.A, (float)affine.B, (float)affine.C, (float)affine.D, (float)affine.E, (float)affine.F);
    }
}
