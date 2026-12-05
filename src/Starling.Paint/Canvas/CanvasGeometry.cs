// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using Starling.Common.Canvas;

namespace Starling.Paint.Canvas;

/// <summary>Converts canvas geometry to ImageSharp.Drawing paths and strokes.</summary>
internal static class CanvasGeometry
{
    // Points far outside any bitmap still rasterize correctly when clamped,
    // and stay inside float range.
    private const double CoordinateLimit = 1e7;

    /// <summary>The path as ImageSharp figures, or null when it has no figure
    /// with more than one point.</summary>
    public static IPath? ToPath(CanvasPath path)
    {
        var builder = new PathBuilder();
        var verbs = path.Verbs;
        var points = path.Points;
        var p = 0;
        var segments = 0;
        PointF start = default;
        PointF current = default;
        for (var v = 0; v < verbs.Count; v++)
        {
            switch (verbs[v])
            {
                case CanvasPathVerb.MoveTo:
                    builder.StartFigure();
                    current = start = Point(points[p], points[p + 1]);
                    builder.MoveTo(current);
                    p += 2;
                    break;
                case CanvasPathVerb.LineTo:
                    {
                        var next = Point(points[p], points[p + 1]);
                        builder.LineTo(next);
                        current = next;
                        segments++;
                        p += 2;
                        break;
                    }
                case CanvasPathVerb.CubicTo:
                    {
                        var c1 = Point(points[p], points[p + 1]);
                        var c2 = Point(points[p + 2], points[p + 3]);
                        var end = Point(points[p + 4], points[p + 5]);
                        builder.AddCubicBezier(current, c1, c2, end);
                        current = end;
                        segments++;
                        p += 6;
                        break;
                    }
                case CanvasPathVerb.Close:
                    builder.CloseFigure();
                    current = start;
                    break;
            }
        }

        return segments == 0 ? null : builder.Build();
    }

    public static Matrix4x4 ToMatrix(CanvasMatrix m) => new(
        (float)m.A, (float)m.B, 0f, 0f,
        (float)m.C, (float)m.D, 0f, 0f,
        0f, 0f, 1f, 0f,
        (float)m.E, (float)m.F, 0f, 1f);

    /// <summary>
    /// The device-space outline of the stroke of a device-space path. The
    /// path goes back to user space so the line width, dashes and joins follow
    /// the transform, as the canvas stroke steps require. Null when nothing
    /// would be drawn.
    /// </summary>
    public static IPath? StrokeOutline(CanvasPath path, CanvasStrokeStyle style, CanvasMatrix transform)
    {
        if (transform.Invert() is not { } inverse || !(style.LineWidth > 0) || !double.IsFinite(style.LineWidth))
        {
            return null;
        }

        if (ToPath(path.Transformed(inverse)) is not { } user)
        {
            return null;
        }

        var width = (float)style.LineWidth;
        var options = new StrokeOptions
        {
            LineCap = style.LineCap switch
            {
                Common.Canvas.CanvasLineCap.Round => LineCap.Round,
                Common.Canvas.CanvasLineCap.Square => LineCap.Square,
                _ => LineCap.Butt,
            },
            LineJoin = style.LineJoin switch
            {
                Common.Canvas.CanvasLineJoin.Round => LineJoin.Round,
                Common.Canvas.CanvasLineJoin.Bevel => LineJoin.Bevel,
                _ => LineJoin.MiterRevert,
            },
            MiterLimit = style.MiterLimit,
        };

        IPath outline;
        if (style.Dash.Count > 0)
        {
            // ImageSharp measures dashes in multiples of the line width.
            var pattern = new float[style.Dash.Count];
            for (var i = 0; i < pattern.Length; i++)
            {
                pattern[i] = (float)(style.Dash[i] / style.LineWidth);
            }

            outline = user.GenerateOutline(width, pattern, (float)(style.DashOffset / style.LineWidth), options);
        }
        else
        {
            outline = user.GenerateOutline(width, options);
        }

        return outline.Transform(ToMatrix(transform));
    }

    private static PointF Point(double x, double y) =>
        new((float)Math.Clamp(x, -CoordinateLimit, CoordinateLimit), (float)Math.Clamp(y, -CoordinateLimit, CoordinateLimit));
}
