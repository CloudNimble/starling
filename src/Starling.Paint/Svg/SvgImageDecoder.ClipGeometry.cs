// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Xml.Linq;
using SixLabors.ImageSharp.Drawing;
using Starling.Paint.DisplayList;

namespace Starling.Paint.Svg;

public static partial class SvgImageDecoder
{
    private static readonly IReadOnlyDictionary<string, XElement> NoElements = new Dictionary<string, XElement>();

    /// <summary>
    /// The region one child of a <c>&lt;clipPath&gt;</c> adds to the clip,
    /// mapped from the clip's user space by <paramref name="transform"/>, or
    /// null when it adds none: it is not a shape, or it is not displayed or
    /// visible (CSS Masking 1 §14.3.5). <paramref name="viewport"/> is the
    /// size percentages resolve against.
    /// </summary>
    internal static ClipShape? ClipChildRegion(XElement child, Vector2 viewport, Matrix3x2 transform)
    {
        if (ReadInlineProperty(child, "display")?.Trim() is "none"
            || ReadInlineProperty(child, "visibility")?.Trim() is "hidden" or "collapse")
        {
            return null;
        }

        var ctx = new SvgRenderContext(new SvgStyleSheet(), NoElements, NoElements, viewport);
        if (GetShapePath(child, ctx) is not { } path)
        {
            return null;
        }

        var evenOdd = ReadInlineProperty(child, "clip-rule")?.Trim() is "evenodd";
        return Region(path, evenOdd, LocalTransform(child, ctx) * transform);
    }

    /// <summary>
    /// The region of SVG path data <paramref name="data"/> mapped by
    /// <paramref name="transform"/>; empty when the data draws nothing.
    /// </summary>
    internal static ClipShape PathDataRegion(string data, bool evenOdd, Matrix3x2 transform)
        => SvgPathParser.Parse(data) is { } path ? Region(path, evenOdd, transform) : ClipShape.Empty.Instance;

    // Flattened to contours, so hit testing and paint fill the same polygons.
    private static ClipShape Region(IPath path, bool evenOdd, Matrix3x2 transform)
    {
        var contours = new List<IReadOnlyList<(double X, double Y)>>();
        foreach (var simple in path.Flatten())
        {
            var points = simple.Points.Span;
            if (points.Length < 3)
            {
                continue;
            }

            var contour = new (double X, double Y)[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var p = Vector2.Transform(points[i], transform);
                contour[i] = (p.X, p.Y);
            }

            contours.Add(contour);
        }

        return contours.Count == 0 ? ClipShape.Empty.Instance : new ClipShape.Polygon(contours, evenOdd);
    }

    /// <summary>The <c>transform</c> of <paramref name="element"/>, which maps its content into its parent's user space.</summary>
    internal static Matrix3x2 ElementTransform(XElement element, Vector2 viewport)
        => LocalTransform(element, new SvgRenderContext(new SvgStyleSheet(), NoElements, NoElements, viewport));

    /// <summary>The fragment id of a <c>url(#id)</c> property on <paramref name="element"/>, or null.</summary>
    internal static string? UrlReference(XElement element, string property)
        => ParseUrlRef(ReadInlineProperty(element, property));
}
