// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Xml.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Starling.Dom.Svg;

namespace Starling.Paint.Svg;

/// <summary>[Spec] SVG 2 §15.6 <c>pointer-events</c>.</summary>
internal enum SvgPointerEvents
{
    VisiblePainted,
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

/// <summary>What hit testing reads from an element's computed style.</summary>
/// <param name="Displayed">False for <c>display: none</c>, which hides the subtree.</param>
/// <param name="Visible">True for <c>visibility: visible</c>.</param>
/// <param name="PointerEvents">The element's <c>pointer-events</c>.</param>
/// <param name="HasFill">False for <c>fill: none</c>.</param>
/// <param name="HasStroke">False for <c>stroke: none</c>.</param>
/// <param name="StrokeWidth">In user units.</param>
/// <param name="EvenOdd">True for <c>fill-rule: evenodd</c>.</param>
/// <param name="Pen">The stroke width, caps, joins and dashes the stroke area is outlined with.</param>
internal readonly record struct SvgHitStyle(
    bool Displayed, bool Visible, SvgPointerEvents PointerEvents, bool HasFill, bool HasStroke, float StrokeWidth, bool EvenOdd, SvgStyle Pen);

public static partial class SvgImageDecoder
{
    // Elements that never render themselves; references draw from them.
    private static readonly HashSet<string> s_neverRendered = new(StringComparer.OrdinalIgnoreCase)
    {
        "defs", "clipPath", "mask", "marker", "pattern", "symbol", "linearGradient", "radialGradient",
        "filter", "style", "title", "desc", "metadata", "script",
    };

    /// <summary>
    /// The map from the root's user space to a <paramref name="width"/> x
    /// <paramref name="height"/> viewport, and the size percentages resolve
    /// against: the view box, or one made from the natural size, through
    /// <c>preserveAspectRatio</c>. Without either, a user unit is
    /// <paramref name="scale"/> viewport units.
    /// </summary>
    internal static (Matrix3x2 Transform, Vector2 Viewport) ViewportOf(SvgImage image, float width, float height, float scale)
    {
        var natural = image.Natural;
        var box = image.ViewBox
            ?? (natural.Width is { } nw && natural.Height is { } nh ? (0d, 0d, nw, nh) : null);
        if (box is { } b)
        {
            var (sx, sy, tx, ty) = SvgViewport.ViewBoxTransform(b, Attr(image.Root, "preserveAspectRatio"), width, height);
            return (new Matrix3x2((float)sx, 0, 0, (float)sy, (float)tx, (float)ty), new Vector2((float)b.Width, (float)b.Height));
        }

        return (Matrix3x2.CreateScale(scale), new Vector2(width / scale, height / scale));
    }

    /// <summary>
    /// The map from <paramref name="node"/>'s user space to the viewport of
    /// <paramref name="image"/> at <paramref name="width"/> x
    /// <paramref name="height"/>, through every ancestor's transform and
    /// nested viewport. Null when the node is not in the image's tree.
    /// </summary>
    internal static Matrix3x2? UserToViewport(SvgImage image, XElement node, float width, float height)
    {
        var (viewportTransform, viewport) = ViewportOf(image, width, height, 1f);
        return ChainTransform(image, node, viewportTransform, new SvgRenderContext(new SvgStyleSheet(), NoElements, NoElements, viewport));
    }

    // Composes the transforms and nested viewports from the root down to
    // node, onto start. Null when node is not in the image's tree.
    private static Matrix3x2? ChainTransform(SvgImage image, XElement node, Matrix3x2 start, SvgRenderContext ctx)
    {
        var chain = new List<XElement>();
        for (var current = node; current is not null; current = current.Parent)
        {
            chain.Add(current);
        }

        if (!ReferenceEquals(chain[^1], image.Root))
        {
            return null;
        }

        var transform = start;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var element = chain[i];
            transform = LocalTransform(element, ctx) * transform;
            if (i > 0 && element.Parent is not null && element.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
            {
                transform = NestedViewport(element, ctx) * transform;
            }
        }

        return transform;
    }

    /// <summary>The bounding box of <paramref name="node"/> in its own user
    /// space (SVG 2 §8.10), or null when it has no geometry.</summary>
    internal static RectangleF? BoundingBox(SvgImage image, XElement node, float width, float height)
    {
        var (_, viewport) = ViewportOf(image, width, height, 1f);
        var ctx = new SvgRenderContext(new SvgStyleSheet(), image.Document.PaintServers, image.Document.ElementsById, viewport);
        return ObjectBoundingBox(node, ctx, depth: 0);
    }

    /// <summary>The outline of a shape in its own user space, or null when it is not a shape.</summary>
    internal static IPath? ShapePath(SvgImage image, XElement node, float width, float height)
    {
        var (_, viewport) = ViewportOf(image, width, height, 1f);
        return GetShapePath(node, new SvgRenderContext(new SvgStyleSheet(), NoElements, NoElements, viewport));
    }

    /// <summary>
    /// [Spec] SVG 2 §15.6: the topmost node whose painted or
    /// <c>pointer-events</c> area holds <paramref name="point"/>, a point in
    /// the viewport of <paramref name="image"/> at <paramref name="width"/> x
    /// <paramref name="height"/>. A hit inside a <c>&lt;use&gt;</c> instance
    /// returns the <c>use</c> element. Null when no node is hit.
    /// <paramref name="styleOf"/> is null for a node with no style, which is not hit.
    /// </summary>
    internal static XElement? HitTest(SvgImage image, float width, float height, Vector2 point, Func<XElement, SvgHitStyle?> styleOf)
    {
        var (viewportTransform, viewport) = ViewportOf(image, width, height, 1f);
        var ctx = new SvgRenderContext(new SvgStyleSheet(), image.Document.PaintServers, image.Document.ElementsById, viewport);
        return HitNode(image.Root, viewportTransform, point, styleOf, ctx, depth: 0, all: null);
    }

    /// <summary>Every node <see cref="HitTest"/> could return at
    /// <paramref name="point"/>, topmost first.</summary>
    internal static List<XElement> HitTestAll(SvgImage image, float width, float height, Vector2 point, Func<XElement, SvgHitStyle?> styleOf)
    {
        var (viewportTransform, viewport) = ViewportOf(image, width, height, 1f);
        var ctx = new SvgRenderContext(new SvgStyleSheet(), image.Document.PaintServers, image.Document.ElementsById, viewport);
        var all = new List<XElement>();
        HitNode(image.Root, viewportTransform, point, styleOf, ctx, depth: 0, all);
        return all;
    }

    // Returns the topmost hit. With all, also adds every hit to it, topmost first.
    private static XElement? HitNode(
        XElement el, Matrix3x2 parentTransform, Vector2 point, Func<XElement, SvgHitStyle?> styleOf, SvgRenderContext ctx, int depth,
        List<XElement>? all)
    {
        if (depth > MaxClipDepth * 4 || s_neverRendered.Contains(el.Name.LocalName) || styleOf(el) is not { Displayed: true } style)
        {
            return null;
        }

        var transform = LocalTransform(el, ctx) * parentTransform;

        // CSS Masking 1 §5.1: outside its clip path nothing in the element is hit.
        if (UrlReference(el, "clip-path") is { } clipId
            && ctx.ElementsById.TryGetValue(clipId, out var clip)
            && clip.Name.LocalName.Equals("clipPath", StringComparison.OrdinalIgnoreCase))
        {
            var objectBox = ObjectBoundingBox(el, ctx, depth: 0) ?? RectangleF.Empty;
            var region = ClipPathRegion(clip, id => ctx.ElementsById.GetValueOrDefault(id), ctx.Viewport, objectBox, transform);
            if (!region.Contains(point.X, point.Y))
            {
                return null;
            }
        }

        switch (el.Name.LocalName)
        {
            case "svg" or "g" or "a" or "switch":
                var inner = el.Parent is not null && el.Name.LocalName == "svg" ? NestedViewport(el, ctx) * transform : transform;
                XElement? topmost = null;
                foreach (var child in el.Elements().Reverse())
                {
                    if (HitNode(child, inner, point, styleOf, ctx, depth + 1, all) is { } hit)
                    {
                        if (all is null)
                        {
                            return hit;
                        }

                        topmost ??= hit;
                    }
                }

                return topmost;

            case "use":
                if ((Attr(el, "href") ?? Attr(el, "xlink:href"))?.Trim() is ['#', .. var id]
                    && ctx.ElementsById.TryGetValue(id, out var target))
                {
                    var x = ParseLengthPct(Attr(el, "x"), ctx.Viewport.X) ?? 0;
                    var y = ParseLengthPct(Attr(el, "y"), ctx.Viewport.Y) ?? 0;
                    var placed = Matrix3x2.CreateTranslation(x, y) * transform;
                    var hit = target.Name.LocalName.Equals("symbol", StringComparison.OrdinalIgnoreCase)
                        ? target.Elements().Reverse().Select(child => HitNode(child, placed, point, styleOf, ctx, depth + 1, all: null)).FirstOrDefault(h => h is not null)
                        : HitNode(target, placed, point, styleOf, ctx, depth + 1, all: null);
                    return hit is null ? null : Found(el);
                }

                return null;

            // [Spec] SVG 2 §15.6: text is hit in its glyph cells.
            case "text":
                foreach (var (owner, cell) in TextCells(el, ctx.Viewport).Reverse())
                {
                    if (HitsShape(new RectanglePolygon(cell), transform, point, style with { HasStroke = false }, nonScalingStroke: false))
                    {
                        return Found(owner);
                    }
                }

                return null;

            // An image is hit in its viewport, as if filled.
            case "image":
                var area = new RectanglePolygon(
                    ParseLengthPct(Attr(el, "x"), ctx.Viewport.X) ?? 0,
                    ParseLengthPct(Attr(el, "y"), ctx.Viewport.Y) ?? 0,
                    ParseLengthPct(Attr(el, "width"), ctx.Viewport.X) ?? 0,
                    ParseLengthPct(Attr(el, "height"), ctx.Viewport.Y) ?? 0);
                return HitsShape(area, transform, point, style with { HasFill = true, HasStroke = false }, nonScalingStroke: false) ? Found(el) : null;
        }

        return GetShapePath(el, ctx) is { } path && HitsShape(path, transform, point, style, IsNonScalingStroke(el)) ? Found(el) : null;

        XElement Found(XElement hit)
        {
            all?.Add(hit);
            return hit;
        }
    }

    private static bool HitsShape(IPath path, Matrix3x2 transform, Vector2 point, SvgHitStyle style, bool nonScalingStroke)
    {
        if (!Matrix3x2.Invert(transform, out var inverse))
        {
            return false;
        }

        var local = Vector2.Transform(point, inverse);
        var (fill, stroke, visibleOnly) = style.PointerEvents switch
        {
            SvgPointerEvents.None => (false, false, false),
            SvgPointerEvents.VisibleFill => (true, false, true),
            SvgPointerEvents.VisibleStroke => (false, true, true),
            SvgPointerEvents.Visible => (true, true, true),
            SvgPointerEvents.Painted => (style.HasFill, style.HasStroke, false),
            SvgPointerEvents.Fill => (true, false, false),
            SvgPointerEvents.Stroke => (false, true, false),
            SvgPointerEvents.All or SvgPointerEvents.BoundingBox => (true, true, false),
            _ => (style.HasFill, style.HasStroke, true),
        };
        if (visibleOnly && !style.Visible)
        {
            return false;
        }

        if (style.PointerEvents is SvgPointerEvents.BoundingBox)
        {
            return path.Bounds.Contains(local.X, local.Y);
        }

        // The flattened regions paint and clip-path hit testing use.
        if (fill && Region(path, style.EvenOdd, transform).Contains(point.X, point.Y))
        {
            return true;
        }

        // A non-scaling stroke's width is in the viewport's units, where the point is.
        // The outline the renderer strokes, with its caps, joins and dashes.
        return stroke && style.StrokeWidth > 0
            && (nonScalingStroke
                ? Region(BuildPen(Color.Black, style.Pen).GeneratePath(path.Transform(new Matrix4x4(transform))), evenOdd: false, Matrix3x2.Identity)
                : Region(BuildPen(Color.Black, style.Pen).GeneratePath(path), evenOdd: false, transform)).Contains(point.X, point.Y);
    }

    /// <summary>True when <paramref name="point"/>, in the path's space, is in its fill area.</summary>
    internal static bool FillContains(IPath path, bool evenOdd, Vector2 point)
        => Region(path, evenOdd, Matrix3x2.Identity).Contains(point.X, point.Y);

    /// <summary>True when <paramref name="point"/>, in the path's space, is in its stroke area.</summary>
    internal static bool StrokeContains(IPath path, float width, Vector2 point)
        => width > 0 && Region(path.GenerateOutline(width), evenOdd: false, Matrix3x2.Identity).Contains(point.X, point.Y);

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

    /// <summary>
    /// Draws the part of <paramref name="image"/> that <paramref name="changed"/>,
    /// in the root's user space, bounds into <paramref name="rgba"/>, which
    /// holds the image as <see cref="Render"/> drew it before the change.
    /// Every shape that reaches the region draws again from a transparent
    /// region, so the result equals a full draw. False, with
    /// <paramref name="rgba"/> unspecified, when the region is most of the
    /// raster or the content there draws outside its shapes' bounds.
    /// </summary>
    internal static bool RenderRegion(SvgImage image, Span<byte> rgba, int width, int height, float scale, RectangleF changed)
    {
        var (viewportTransform, viewport) = ViewportOf(image, width, height, scale);
        var device = TransformBounds(changed, viewportTransform);
        var x0 = Math.Max(0, (int)MathF.Floor(device.Left) - 1);
        var y0 = Math.Max(0, (int)MathF.Floor(device.Top) - 1);
        var x1 = Math.Min(width, (int)MathF.Ceiling(device.Right) + 1);
        var y1 = Math.Min(height, (int)MathF.Ceiling(device.Bottom) + 1);
        if (x1 <= x0 || y1 <= y0)
        {
            return true;
        }

        var (regionWidth, regionHeight) = (x1 - x0, y1 - y0);
        if ((long)regionWidth * regionHeight * 2 > (long)width * height)
        {
            return false;
        }

        var document = image.Document;
        var transform = viewportTransform * Matrix3x2.CreateTranslation(-x0, -y0);
        var ctx = new SvgRenderContext(document.Sheet, document.PaintServers, document.ElementsById, viewport)
        {
            DeviceWidth = regionWidth,
            DeviceHeight = regionHeight,
            HostScale = scale,
            Cull = new RectangleF(0, 0, regionWidth, regionHeight),
            RootToDevice = transform,
        };
        var rootStyle = new SvgStyle { CurrentColor = ToImageSharpColor(image.CurrentColor) };
        using var region = new Image<Rgba32>(regionWidth, regionHeight, new Rgba32(0, 0, 0, 0));
        region.Mutate(imageCtx => imageCtx.Paint(canvas => RenderElement(canvas, image.Root, rootStyle, transform, ctx)));
        foreach (var disposable in ctx.Pending)
        {
            disposable.Dispose();
        }

        if (ctx.NeedsFullDraw)
        {
            return false;
        }

        var pixels = new byte[regionWidth * regionHeight * 4];
        region.CopyPixelDataTo(pixels);
        var row = regionWidth * 4;
        for (var y = 0; y < regionHeight; y++)
        {
            pixels.AsSpan(y * row, row).CopyTo(rgba.Slice(((y0 + y) * width + x0) * 4, row));
        }

        return true;
    }

    /// <summary>
    /// The bounds of <paramref name="node"/>'s painted outline in the root's
    /// user space, padded by <paramref name="pad"/> user units of its own;
    /// empty when it has no geometry. Null when the image has no fixed user
    /// space or the node is not in its tree.
    /// </summary>
    internal static RectangleF? RootBounds(SvgImage image, XElement node, float pad)
    {
        var natural = image.Natural;
        Vector2 viewport;
        if (image.ViewBox is { } box)
        {
            viewport = new Vector2((float)box.Width, (float)box.Height);
        }
        else if (natural.Width is { } nw && natural.Height is { } nh)
        {
            viewport = new Vector2((float)nw, (float)nh);
        }
        else
        {
            return null;
        }

        var ctx = new SvgRenderContext(new SvgStyleSheet(), image.Document.PaintServers, image.Document.ElementsById, viewport);
        if (ChainTransform(image, node, Matrix3x2.Identity, ctx) is not { } transform)
        {
            return null;
        }

        return ObjectBoundingBox(node, ctx, depth: 0) is { } bounds
            ? TransformBounds(Pad(bounds, pad), transform)
            : RectangleF.Empty;
    }

    private static RectangleF Pad(RectangleF rect, float pad)
        => new(rect.X - pad, rect.Y - pad, rect.Width + (2 * pad), rect.Height + (2 * pad));

    // A nested svg's own viewport: its x and y, then its view box.
    private static Matrix3x2 NestedViewport(XElement el, SvgRenderContext ctx)
    {
        var x = ParseLengthPct(Attr(el, "x"), ctx.Viewport.X) ?? 0;
        var y = ParseLengthPct(Attr(el, "y"), ctx.Viewport.Y) ?? 0;
        var inner = Matrix3x2.CreateTranslation(x, y);
        if (SvgViewport.ViewBox(Attr(el, "viewBox")) is { } v)
        {
            var w = ParseLengthPct(Attr(el, "width"), ctx.Viewport.X) ?? ctx.Viewport.X;
            var h = ParseLengthPct(Attr(el, "height"), ctx.Viewport.Y) ?? ctx.Viewport.Y;
            var (sx, sy, tx, ty) = SvgViewport.ViewBoxTransform(v, Attr(el, "preserveAspectRatio"), w, h);
            inner = new Matrix3x2((float)sx, 0, 0, (float)sy, (float)tx, (float)ty) * inner;
        }

        return inner;
    }
}
