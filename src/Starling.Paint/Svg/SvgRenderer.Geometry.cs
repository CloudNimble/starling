// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using Starling.Paint.DisplayList;

namespace Starling.Paint.Svg;

/// <summary>[Spec] SVG 2 §15.6 <c>pointer-events</c>.</summary>
internal enum SvgPointerEvents
{
    VisiblePainted = 0,
    VisibleFill,
    VisibleStroke,
    Visible,
    Painted,
    Fill,
    Stroke,
    All,
    BoundingBox,
    None,
}

internal static partial class SvgRenderer
{
    /// <summary>
    /// [Spec] CSS Masking 1 §14.3.5: the region <paramref name="clip"/> lets
    /// through for an element whose user space <paramref name="transform"/>
    /// maps and whose object bounding box is <paramref name="objectBox"/>: the
    /// union of its children, each clipped by its own <c>clip-path</c>,
    /// intersected with the clip's own <c>clip-path</c>.
    /// <paramref name="viewport"/> is the size percentages resolve against.
    /// </summary>
    internal static ClipShape ClipPathRegion(
        SvgNode.ClipPath clip, ISvgReferences refs, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform, SvgRenderContext? ctx = null)
        => ClipPathRegion(clip, refs, viewport, objectBox, transform, ctx, depth: 0);

    private static ClipShape ClipPathRegion(
        SvgNode.ClipPath clip, ISvgReferences refs, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform, SvgRenderContext? ctx, int depth)
    {
        var childViewport = clip.BoundingBoxUnits ? Vector2.One : viewport;
        var units = clip.BoundingBoxUnits
            ? Matrix3x2.CreateScale(objectBox.Width, objectBox.Height) * Matrix3x2.CreateTranslation(objectBox.X, objectBox.Y)
            : Matrix3x2.Identity;
        var clipTransform = LocalTransform(clip, viewport) * units * transform;
        var inheritedEvenOdd = clip.ClipEvenOdd ?? false;

        var parts = new List<ClipShape>();
        foreach (var child in clip.Children)
        {
            if (ClipChildRegion(clip, child, refs, childViewport, clipTransform, inheritedEvenOdd, ctx, depth) is not { } part)
            {
                continue;
            }

            if (ReferencedClip(child, refs, viewport, objectBox, transform, ctx, depth) is { } childClip)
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

        return ReferencedClip(clip, refs, viewport, objectBox, transform, ctx, depth) is { } outer
            ? new ClipShape.Intersection(region, outer)
            : region;
    }

    // The clip-path: url(#id) of node, or null when it names no clipPath.
    private static ClipShape? ReferencedClip(
        SvgNode node, ISvgReferences refs, Vector2 viewport, RectangleF objectBox, Matrix3x2 transform, SvgRenderContext? ctx, int depth)
    {
        if (depth >= MaxClipDepth || node.ClipPathRef is not { } id || refs.ElementById(id) is not SvgNode.ClipPath target)
        {
            return null;
        }

        ctx?.Track(node, target);
        return ClipPathRegion(target, refs, viewport, objectBox, transform, ctx, depth + 1);
    }

    /// <summary>
    /// The region one child of a <c>&lt;clipPath&gt;</c> adds, mapped from the
    /// clip's user space by <paramref name="transform"/>, or null when it adds
    /// none: it is not a shape, text or a <c>&lt;use&gt;</c> of a shape, or it
    /// is not displayed or visible (CSS Masking 1 §14.3.5).
    /// </summary>
    private static ClipShape? ClipChildRegion(SvgNode clip, SvgNode child, ISvgReferences refs, Vector2 viewport, Matrix3x2 transform,
        bool inheritedEvenOdd, SvgRenderContext? ctx, int depth)
    {
        if (child.Declared.DisplayNone == true || child.Declared.Visible == false)
        {
            return null;
        }

        var local = LocalTransform(child, viewport) * transform;
        var evenOdd = child.ClipEvenOdd ?? inheritedEvenOdd;
        switch (child)
        {
            // SVG 2 §5.6.2: a use element in a clipPath must reference a shape.
            case SvgNode.Use use:
                if (depth >= MaxClipDepth || use.Href is not { } id || refs.ElementById(id) is not SvgNode.Shape target)
                {
                    return null;
                }

                ctx?.Track(clip, target);
                var placed = Matrix3x2.CreateTranslation(use.X?.Resolve(viewport.X) ?? 0, use.Y?.Resolve(viewport.Y) ?? 0) * local;
                return ClipChildRegion(clip, target, refs, viewport, placed, evenOdd, ctx, depth + 1);

            // Glyph outlines fill by the nonzero rule.
            case SvgNode.Text text:
                return TextOutline(text, viewport) is { } glyphs ? Region(glyphs, evenOdd: false, local) : null;

            case SvgNode.Shape shape:
                return shape.PathFor(viewport) is { } path ? Region(path, evenOdd, local) : null;

            default:
                return null;
        }
    }

    /// <summary>The region of SVG path data <paramref name="data"/> mapped by
    /// <paramref name="transform"/>; empty when the data draws nothing.</summary>
    internal static ClipShape PathDataRegion(string data, bool evenOdd, Matrix3x2 transform)
        => SvgPathParser.Parse(data) is { } path ? Region(path, evenOdd, transform) : ClipShape.Empty.Instance;

    // Flattened to contours, so hit testing and paint fill the same polygons.
    internal static ClipShape Region(IPath path, bool evenOdd, Matrix3x2 transform)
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

    /// <summary>
    /// The map from <paramref name="node"/>'s user space to the root's
    /// viewport space, starting from <paramref name="start"/>: every
    /// ancestor's transform and nested viewport, and the node's own transform.
    /// </summary>
    internal static Matrix3x2 ChainTransform(SvgNode node, Matrix3x2 start, Vector2 viewport)
    {
        var chain = new List<SvgNode>();
        for (var current = node; current is not null; current = current.Parent)
        {
            chain.Add(current);
        }

        var transform = start;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var element = chain[i];
            transform = LocalTransform(element, viewport) * transform;
            if (i > 0 && element is SvgNode.Viewport nested)
            {
                transform = NestedViewport(nested, viewport) * transform;
            }
        }

        return transform;
    }

    /// <summary>
    /// [Spec] SVG 2 §15.6: the topmost node whose painted or
    /// <c>pointer-events</c> area holds <paramref name="point"/>, in the
    /// space <paramref name="rootTransform"/> maps the root's user space into.
    /// A hit inside a <c>&lt;use&gt;</c> instance returns the <c>use</c>.
    /// With <paramref name="all"/>, every hit is added to it, topmost first.
    /// </summary>
    internal static SvgNode? HitTest(SvgNode root, SvgStyle rootStyle, ISvgReferences refs, Matrix3x2 rootTransform, Vector2 viewport, Vector2 point,
        List<SvgNode>? all)
        => HitNode(root, rootStyle, refs, rootTransform, viewport, point, depth: 0, all);

    private static SvgNode? HitNode(SvgNode node, SvgStyle rootStyle, ISvgReferences refs, Matrix3x2 parentTransform, Vector2 viewport, Vector2 point,
        int depth, List<SvgNode>? all)
    {
        if (depth > MaxClipDepth * 4
            || node is SvgNode.Group { Kind: SvgGroupKind.Defs or SvgGroupKind.Symbol } or SvgNode.PaintServer or SvgNode.ClipPath
                or SvgNode.Mask or SvgNode.Marker or SvgNode.Filter or SvgNode.Stop or SvgNode.FilterPrimitive or SvgNode.TextChunk
                or SvgNode.TextSpan)
        {
            return null;
        }

        var style = node.InPlaceStyle(rootStyle);
        if (style.DisplayNone)
        {
            return null;
        }

        var transform = LocalTransform(node, viewport) * parentTransform;

        // CSS Masking 1 §5.1: outside its clip path nothing in the element is hit.
        if (node.ClipPathRef is { } clipId && refs.ElementById(clipId) is SvgNode.ClipPath clip)
        {
            var objectBox = ObjectBoundingBox(node, viewport, depth: 0) ?? RectangleF.Empty;
            if (!ClipPathRegion(clip, refs, viewport, objectBox, transform).Contains(point.X, point.Y))
            {
                return null;
            }
        }

        switch (node)
        {
            case SvgNode.Group { Kind: SvgGroupKind.G or SvgGroupKind.Anchor or SvgGroupKind.Switch } or SvgNode.OuterSvg or SvgNode.Viewport:
                var inner = node is SvgNode.Viewport nested ? NestedViewport(nested, viewport) * transform : transform;
                SvgNode? topmost = null;
                for (var i = node.Children.Count - 1; i >= 0; i--)
                {
                    if (HitNode(node.Children[i], rootStyle, refs, inner, viewport, point, depth + 1, all) is { } hit)
                    {
                        if (all is null)
                        {
                            return hit;
                        }

                        topmost ??= hit;
                    }
                }

                return topmost;

            case SvgNode.Use use:
                if (use.Href is { } id && refs.ElementById(id) is { } target)
                {
                    var placed = Matrix3x2.CreateTranslation(use.X?.Resolve(viewport.X) ?? 0, use.Y?.Resolve(viewport.Y) ?? 0) * transform;
                    SvgNode? hit = null;
                    if (target is SvgNode.Group { Kind: SvgGroupKind.Symbol })
                    {
                        for (var i = target.Children.Count - 1; i >= 0 && hit is null; i--)
                        {
                            hit = HitNode(target.Children[i], rootStyle, refs, placed, viewport, point, depth + 1, all: null);
                        }
                    }
                    else
                    {
                        hit = HitNode(target, rootStyle, refs, placed, viewport, point, depth + 1, all: null);
                    }

                    return hit is null ? null : Found(use);
                }

                return null;

            // [Spec] SVG 2 §15.6: text is hit in its glyph cells.
            case SvgNode.Text text:
                foreach (var (owner, cell) in TextCells(text, viewport).Reverse())
                {
                    if (HitsShape(new RectanglePolygon(cell), transform, point, style, node.PointerEvents, hasFill: HasFill(style), hasStroke: false,
                        nonScalingStroke: false))
                    {
                        return Found(owner);
                    }
                }

                return null;

            // An image is hit in its viewport, as if filled.
            case SvgNode.Image image:
                var area = new RectanglePolygon(
                    image.X?.Resolve(viewport.X) ?? 0,
                    image.Y?.Resolve(viewport.Y) ?? 0,
                    image.Width?.Resolve(viewport.X) ?? 0,
                    image.Height?.Resolve(viewport.Y) ?? 0);
                return HitsShape(area, transform, point, style, node.PointerEvents, hasFill: true, hasStroke: false, nonScalingStroke: false)
                    ? Found(image)
                    : null;

            case SvgNode.Shape shape:
                return shape.PathFor(viewport) is { } path
                    && HitsShape(path, transform, point, style, node.PointerEvents, HasFill(style), HasStroke(style), node.NonScalingStroke)
                    ? Found(shape)
                    : null;

            default:
                return null;
        }

        SvgNode Found(SvgNode hit)
        {
            all?.Add(hit);
            return hit;
        }
    }

    private static bool HasFill(SvgStyle style) => style.Fill is not null || style.FillRef is not null;

    private static bool HasStroke(SvgStyle style) => style.Stroke is not null || style.StrokeRef is not null;

    private static bool HitsShape(IPath path, Matrix3x2 transform, Vector2 point, SvgStyle style, SvgPointerEvents pointerEvents, bool hasFill,
        bool hasStroke, bool nonScalingStroke)
    {
        if (!Matrix3x2.Invert(transform, out var inverse))
        {
            return false;
        }

        var local = Vector2.Transform(point, inverse);
        var (fill, stroke, visibleOnly) = pointerEvents switch
        {
            SvgPointerEvents.None => (false, false, false),
            SvgPointerEvents.VisibleFill => (true, false, true),
            SvgPointerEvents.VisibleStroke => (false, true, true),
            SvgPointerEvents.Visible => (true, true, true),
            SvgPointerEvents.Painted => (hasFill, hasStroke, false),
            SvgPointerEvents.Fill => (true, false, false),
            SvgPointerEvents.Stroke => (false, true, false),
            SvgPointerEvents.All or SvgPointerEvents.BoundingBox => (true, true, false),
            _ => (hasFill, hasStroke, true),
        };
        if (visibleOnly && !style.Visible)
        {
            return false;
        }

        if (pointerEvents is SvgPointerEvents.BoundingBox)
        {
            return path.Bounds.Contains(local.X, local.Y);
        }

        if (fill && Region(path, style.FillEvenOdd, transform).Contains(point.X, point.Y))
        {
            return true;
        }

        // A non-scaling stroke's width is in the viewport's units, where the point is.
        return stroke && style.StrokeWidth > 0
            && (nonScalingStroke
                ? Region(StrokeOutline(path.Transform(new Matrix4x4(transform)), style), evenOdd: false, Matrix3x2.Identity)
                : Region(StrokeOutline(path, style), evenOdd: false, transform)).Contains(point.X, point.Y);
    }

    /// <summary>The outline of the area the style strokes along <paramref name="path"/>,
    /// with its width, caps, joins, miter limit and dashes.</summary>
    internal static IPath StrokeOutline(IPath path, SvgStyle style)
        => BuildPen(Color.Black, style, style.StrokeWidth).GeneratePath(path);

    /// <summary>True when <paramref name="point"/>, in the path's space, is in its fill area.</summary>
    internal static bool FillContains(IPath path, bool evenOdd, Vector2 point)
        => Region(path, evenOdd, Matrix3x2.Identity).Contains(point.X, point.Y);

    /// <summary>The length of the flattened outline, closing segments included.</summary>
    internal static double OutlineLength(IPath path)
    {
        var length = 0d;
        foreach (var (from, to) in Segments(path))
        {
            length += Vector2.Distance(from, to);
        }

        return length;
    }

    /// <summary>The outline point <paramref name="distance"/> along the flattened
    /// outline, clamped to its ends; null for an empty outline.</summary>
    internal static Vector2? PointAlong(IPath path, double distance)
    {
        Vector2? last = null;
        var remaining = Math.Max(0, distance);
        foreach (var (from, to) in Segments(path))
        {
            last ??= from;
            var length = Vector2.Distance(from, to);
            if (remaining <= length)
            {
                return length == 0 ? from : Vector2.Lerp(from, to, (float)(remaining / length));
            }

            remaining -= length;
            last = to;
        }

        return last;
    }

    private static IEnumerable<(Vector2 From, Vector2 To)> Segments(IPath path)
    {
        foreach (var simple in path.Flatten())
        {
            var points = simple.Points.ToArray();
            for (var i = 1; i < points.Length; i++)
            {
                yield return ((Vector2)points[i - 1], (Vector2)points[i]);
            }

            if (simple.IsClosed && points.Length > 1)
            {
                yield return ((Vector2)points[^1], (Vector2)points[0]);
            }
        }
    }
}
