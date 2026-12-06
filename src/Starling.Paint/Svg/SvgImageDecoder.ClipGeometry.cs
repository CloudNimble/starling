// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Xml.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using Starling.Paint.DisplayList;

namespace Starling.Paint.Svg;

public static partial class SvgImageDecoder
{
    private static readonly IReadOnlyDictionary<string, XElement> NoElements = new Dictionary<string, XElement>();

    // Bounds clip-path and use chains between elements, which also stops a cycle.
    private const int MaxClipDepth = 16;

    /// <summary>
    /// [Spec] CSS Masking 1 §14.3.5: the region <paramref name="clip"/>, a
    /// <c>&lt;clipPath&gt;</c>, lets through for an element whose user space
    /// <paramref name="transform"/> maps and whose object bounding box is
    /// <paramref name="objectBox"/>. The union of its children, each clipped
    /// by its own <c>clip-path</c>, intersected with the clip's own
    /// <c>clip-path</c>. <paramref name="byId"/> finds the elements that
    /// <c>url(#id)</c> and <c>&lt;use&gt;</c> name. <paramref name="viewport"/>
    /// is the size percentages resolve against in user space units.
    /// </summary>
    internal static ClipShape ClipPathRegion(
        XElement clip, Func<string, XElement?> byId, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform)
        => ClipPathRegion(clip, byId, viewport, objectBox, transform, depth: 0);

    private static ClipShape ClipPathRegion(
        XElement clip, Func<string, XElement?> byId, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform, int depth)
    {
        var boundingBoxUnits = string.Equals(Attr(clip, "clipPathUnits")?.Trim(), "objectBoundingBox", StringComparison.Ordinal);
        var childViewport = boundingBoxUnits ? Vector2.One : viewport;
        var units = boundingBoxUnits
            ? Matrix3x2.CreateScale(objectBox.Width, objectBox.Height) * Matrix3x2.CreateTranslation(objectBox.X, objectBox.Y)
            : Matrix3x2.Identity;
        var clipTransform = ElementTransform(clip, viewport) * units * transform;
        var inheritedEvenOdd = IsEvenOdd(clip) ?? false;

        var parts = new List<ClipShape>();
        foreach (var child in clip.Elements())
        {
            if (ClipChildRegion(child, byId, childViewport, clipTransform, inheritedEvenOdd, depth) is not { } part)
            {
                continue;
            }

            if (ReferencedClip(child, byId, viewport, objectBox, transform, depth) is { } childClip)
            {
                part = new ClipShape.Intersection(part, childClip);
            }

            parts.Add(part);
        }

        // An empty clipPath clips everything away.
        var region = parts.Count switch
        {
            0 => ClipShape.Empty.Instance,
            1 => parts[0],
            _ => new ClipShape.Union(parts),
        };

        return ReferencedClip(clip, byId, viewport, objectBox, transform, depth) is { } outer
            ? new ClipShape.Intersection(region, outer)
            : region;
    }

    // The clip-path: url(#id) of element, or null when it names no clipPath.
    private static ClipShape? ReferencedClip(
        XElement element, Func<string, XElement?> byId, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform, int depth)
        => depth < MaxClipDepth
            && UrlReference(element, "clip-path") is { } id
            && byId(id) is { } target
            && target.Name.LocalName.Equals("clipPath", StringComparison.OrdinalIgnoreCase)
                ? ClipPathRegion(target, byId, viewport, objectBox, transform, depth + 1)
                : null;

    /// <summary>
    /// The region one child of a <c>&lt;clipPath&gt;</c> adds to the clip,
    /// mapped from the clip's user space by <paramref name="transform"/>, or
    /// null when it adds none: it is not a shape, text or a <c>&lt;use&gt;</c>
    /// of a shape, or it is not displayed or visible (CSS Masking 1 §14.3.5).
    /// </summary>
    private static ClipShape? ClipChildRegion(
        XElement child, Func<string, XElement?> byId, Vector2 viewport, Matrix3x2 transform, bool inheritedEvenOdd, int depth)
    {
        if (ReadInlineProperty(child, "display")?.Trim() is "none"
            || ReadInlineProperty(child, "visibility")?.Trim() is "hidden" or "collapse")
        {
            return null;
        }

        var ctx = new SvgRenderContext(new SvgStyleSheet(), NoElements, NoElements, viewport);
        var local = LocalTransform(child, ctx) * transform;
        var evenOdd = IsEvenOdd(child) ?? inheritedEvenOdd;

        // SVG 2 §5.6.2: a use element in a clipPath must reference a shape.
        if (child.Name.LocalName.Equals("use", StringComparison.OrdinalIgnoreCase))
        {
            if (depth >= MaxClipDepth
                || (Attr(child, "href") ?? Attr(child, "xlink:href"))?.Trim() is not ['#', .. var id]
                || byId(id) is not { } target
                || GetShapePath(target, ctx) is null)
            {
                return null;
            }

            var x = ParseLengthPct(Attr(child, "x"), viewport.X) ?? 0;
            var y = ParseLengthPct(Attr(child, "y"), viewport.Y) ?? 0;
            return ClipChildRegion(target, byId, viewport, Matrix3x2.CreateTranslation(x, y) * local, evenOdd, depth + 1);
        }

        // Glyph outlines are drawn to fill by the nonzero rule.
        if (child.Name.LocalName.Equals("text", StringComparison.OrdinalIgnoreCase))
        {
            return TextOutline(child, viewport) is { } glyphs ? Region(glyphs, evenOdd: false, local) : null;
        }

        return GetShapePath(child, ctx) is { } path ? Region(path, evenOdd, local) : null;
    }

    private static bool? IsEvenOdd(XElement element)
        => ReadInlineProperty(element, "clip-rule")?.Trim().ToLowerInvariant() switch
        {
            "evenodd" => true,
            "nonzero" => false,
            _ => null,
        };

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
