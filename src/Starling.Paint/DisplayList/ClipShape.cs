// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>
/// A resolved <c>clip-path</c> or rounded box in CSS px, shared by the paint
/// backend, which fills it, and hit testing, which tests points against it.
/// </summary>
public abstract record ClipShape
{
    private ClipShape()
    {
    }

    /// <summary>True when the point lies inside the shape.</summary>
    public abstract bool Contains(double x, double y);

    /// <summary>The smallest rectangle around the shape.</summary>
    public abstract Rect BoundingBox { get; }

    /// <summary>A shape with no area, which clips everything.</summary>
    public sealed record Empty : ClipShape
    {
        public static Empty Instance { get; } = new();

        public override bool Contains(double x, double y) => false;

        public override Rect BoundingBox => default;
    }

    /// <summary>A rectangle whose corners are rounded by <paramref name="Radii"/>.</summary>
    public sealed record RoundedBox(Rect Bounds, CornerRadii Radii) : ClipShape
    {
        public override bool Contains(double x, double y) => ContainsRounded(Bounds, Radii, x, y);

        public override Rect BoundingBox => Bounds;
    }

    /// <summary>An axis-aligned ellipse.</summary>
    public sealed record Ellipse(double CenterX, double CenterY, double RadiusX, double RadiusY) : ClipShape
    {
        public override Rect BoundingBox => new(CenterX - RadiusX, CenterY - RadiusY, 2 * RadiusX, 2 * RadiusY);

        public override bool Contains(double x, double y)
        {
            var dx = (x - CenterX) / RadiusX;
            var dy = (y - CenterY) / RadiusY;
            return (dx * dx) + (dy * dy) <= 1;
        }
    }

    /// <summary>A closed polygon filled by the nonzero rule, as the backend fills it.</summary>
    public sealed record Polygon(IReadOnlyList<(double X, double Y)> Points) : ClipShape
    {
        public override Rect BoundingBox
        {
            get
            {
                double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
                foreach (var (x, y) in Points)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }

                return new Rect(left, top, right - left, bottom - top);
            }
        }

        public override bool Contains(double x, double y)
        {
            var winding = 0;
            for (var i = 0; i < Points.Count; i++)
            {
                var (x0, y0) = Points[i];
                var (x1, y1) = Points[(i + 1) % Points.Count];
                var side = ((x1 - x0) * (y - y0)) - ((x - x0) * (y1 - y0));
                if (y0 <= y)
                {
                    if (y1 > y && side > 0)
                    {
                        winding++;
                    }
                }
                else if (y1 <= y && side < 0)
                {
                    winding--;
                }
            }

            return winding != 0;
        }
    }

    /// <summary>
    /// True when the point lies inside <paramref name="bounds"/> rounded by
    /// <paramref name="radii"/> (CSS Backgrounds 3 §5.3).
    /// </summary>
    public static bool ContainsRounded(Rect bounds, CornerRadii radii, double x, double y)
    {
        if (x < bounds.X || x >= bounds.Right || y < bounds.Y || y >= bounds.Bottom)
        {
            return false;
        }

        return InCorner(bounds.X + radii.TopLeftX, bounds.Y + radii.TopLeftY, radii.TopLeftX, radii.TopLeftY, x, y, x < bounds.X + radii.TopLeftX && y < bounds.Y + radii.TopLeftY)
            && InCorner(bounds.Right - radii.TopRightX, bounds.Y + radii.TopRightY, radii.TopRightX, radii.TopRightY, x, y, x > bounds.Right - radii.TopRightX && y < bounds.Y + radii.TopRightY)
            && InCorner(bounds.Right - radii.BottomRightX, bounds.Bottom - radii.BottomRightY, radii.BottomRightX, radii.BottomRightY, x, y, x > bounds.Right - radii.BottomRightX && y > bounds.Bottom - radii.BottomRightY)
            && InCorner(bounds.X + radii.BottomLeftX, bounds.Bottom - radii.BottomLeftY, radii.BottomLeftX, radii.BottomLeftY, x, y, x < bounds.X + radii.BottomLeftX && y > bounds.Bottom - radii.BottomLeftY);

        static bool InCorner(double cx, double cy, double rx, double ry, double x, double y, bool inCornerSquare)
        {
            if (!inCornerSquare || rx <= 0 || ry <= 0)
            {
                return true;
            }

            var dx = (x - cx) / rx;
            var dy = (y - cy) / ry;
            return (dx * dx) + (dy * dy) <= 1;
        }
    }

    /// <summary>
    /// The <c>clip-path</c> of <paramref name="style"/> as it applies to a box
    /// with border box <paramref name="borderBox"/>, or null when it is
    /// <c>none</c> or a <c>url()</c> reference, which neither paint nor hit
    /// testing resolves.
    /// </summary>
    public static ClipShape? FromStyle(ComputedStyle? style, Rect borderBox, Edges margin, Edges border, Edges padding)
        => style?.Get(PropertyId.ClipPath) is CssClipPath { IsNone: false, IsUrl: false } clip
            ? Resolve(clip, ReferenceBox(clip.GeometryBox, borderBox, margin, border, padding))
            : null;

    /// <summary>
    /// CSS Masking 1 §7.1: the reference box a geometry-box keyword selects.
    /// For a CSS box, <c>fill-box</c> is the content box, and <c>stroke-box</c>
    /// and <c>view-box</c> are the border box, as is the default.
    /// </summary>
    public static Rect ReferenceBox(CssGeometryBox keyword, Rect borderBox, Edges margin, Edges border, Edges padding)
        => keyword switch
        {
            CssGeometryBox.MarginBox => Inset(borderBox, -margin.Top, -margin.Right, -margin.Bottom, -margin.Left),
            CssGeometryBox.PaddingBox => Inset(borderBox, border.Top, border.Right, border.Bottom, border.Left),
            CssGeometryBox.ContentBox or CssGeometryBox.FillBox => Inset(borderBox,
                border.Top + padding.Top, border.Right + padding.Right, border.Bottom + padding.Bottom, border.Left + padding.Left),
            _ => borderBox,
        };

    private static Rect Inset(Rect r, double top, double right, double bottom, double left)
        => new(r.X + left, r.Y + top, Math.Max(0, r.Width - left - right), Math.Max(0, r.Height - top - bottom));

    /// <summary>
    /// Resolves <paramref name="clip"/> against <paramref name="refBox"/>
    /// (CSS Shapes 1 §4). Returns null for <c>none</c> and <c>url()</c>.
    /// </summary>
    public static ClipShape? Resolve(CssClipPath clip, Rect refBox)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.IsNone || clip.IsUrl)
        {
            return null;
        }

        var (bx, by, bw, bh) = (refBox.X, refBox.Y, refBox.Width, refBox.Height);
        if (clip.Shape is null)
        {
            return bw <= 0 || bh <= 0 ? Empty.Instance : new RoundedBox(refBox, CornerRadii.None);
        }

        return clip.Shape switch
        {
            CssCircleShape circle => Circle(circle, bx, by, bw, bh),
            CssEllipseShape ellipse => EllipseShape(ellipse, bx, by, bw, bh),
            CssInsetShape inset => InsetShape(inset, bx, by, bw, bh),
            CssPolygonShape polygon => PolygonShape(polygon, bx, by, bw, bh),
            _ => null,
        };
    }

    // A calc() value resolves to zero.
    private static double Resolve(CssLengthPercentage lp, double basis)
        => lp.IsPercentage ? basis * lp.Percentage / 100d
            : lp.Length is { } l ? Starling.Layout.Block.BlockLayout.ToPx(l)
            : 0d;

    private static ClipShape Circle(CssCircleShape circle, double bx, double by, double bw, double bh)
    {
        var cx = bx + Resolve(circle.Position.X, bw);
        var cy = by + Resolve(circle.Position.Y, bh);
        double radius;
        if (circle.Radius is not null)
        {
            // CSS Shapes 1 §4.2: a percentage is of sqrt((w² + h²) / 2).
            radius = Resolve(circle.Radius, Math.Sqrt(((bw * bw) + (bh * bh)) / 2d));
        }
        else
        {
            var farthest = string.Equals(circle.RadiusKeyword, "farthest-side", StringComparison.OrdinalIgnoreCase);
            radius = farthest
                ? Math.Max(Math.Max(cx - bx, bx + bw - cx), Math.Max(cy - by, by + bh - cy))
                : Math.Min(Math.Min(cx - bx, bx + bw - cx), Math.Min(cy - by, by + bh - cy));
        }

        return radius <= 0 ? Empty.Instance : new Ellipse(cx, cy, radius, radius);
    }

    private static ClipShape EllipseShape(CssEllipseShape ellipse, double bx, double by, double bw, double bh)
    {
        var cx = bx + Resolve(ellipse.Position.X, bw);
        var cy = by + Resolve(ellipse.Position.Y, bh);
        var rx = Radius(ellipse.RadiusX, ellipse.RadiusXKeyword, cx - bx, bx + bw - cx);
        var ry = Radius(ellipse.RadiusY, ellipse.RadiusYKeyword, cy - by, by + bh - cy);
        return rx <= 0 || ry <= 0 ? Empty.Instance : new Ellipse(cx, cy, rx, ry);

        static double Radius(CssLengthPercentage? lp, string? keyword, double near, double far)
            => lp is not null ? Resolve(lp, near + far)
                : string.Equals(keyword, "farthest-side", StringComparison.OrdinalIgnoreCase) ? Math.Max(near, far)
                : Math.Min(near, far);
    }

    private static ClipShape InsetShape(CssInsetShape inset, double bx, double by, double bw, double bh)
    {
        var top = Resolve(inset.Top, bh);
        var right = Resolve(inset.Right, bw);
        var bottom = Resolve(inset.Bottom, bh);
        var left = Resolve(inset.Left, bw);
        var w = bw - left - right;
        var h = bh - top - bottom;

        // CSS Shapes 1 §3.1: insets past 100% leave no area.
        if (w <= 0 || h <= 0)
        {
            return Empty.Instance;
        }

        var bounds = new Rect(bx + left, by + top, w, h);
        if (inset.Radii is not { Count: >= 4 } pairs)
        {
            return new RoundedBox(bounds, CornerRadii.None);
        }

        var radii = new CornerRadii(
            Resolve(pairs[0].H, w), Resolve(pairs[0].V, h),
            Resolve(pairs[1].H, w), Resolve(pairs[1].V, h),
            Resolve(pairs[2].H, w), Resolve(pairs[2].V, h),
            Resolve(pairs[3].H, w), Resolve(pairs[3].V, h));
        return new RoundedBox(bounds, radii.IsZero ? CornerRadii.None : radii);
    }

    private static ClipShape PolygonShape(CssPolygonShape polygon, double bx, double by, double bw, double bh)
    {
        if (polygon.Vertices.Count < 3)
        {
            return Empty.Instance;
        }

        var points = new (double X, double Y)[polygon.Vertices.Count];
        for (var i = 0; i < points.Length; i++)
        {
            var v = polygon.Vertices[i];
            points[i] = (bx + Resolve(v.X, bw), by + Resolve(v.Y, bh));
        }

        return new Polygon(points);
    }
}
