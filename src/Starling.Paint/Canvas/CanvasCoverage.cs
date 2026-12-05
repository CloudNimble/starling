// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Starling.Paint.Canvas;

/// <summary>Antialiased coverage of a shape over a device-pixel rectangle,
/// one byte per pixel, row by row.</summary>
internal sealed class CanvasCoverage
{
    private CanvasCoverage(Rectangle area, byte[] alpha)
    {
        Area = area;
        Alpha = alpha;
    }

    public Rectangle Area { get; }

    public byte[] Alpha { get; }

    /// <summary>Rasterizes what <paramref name="draw"/> paints in white over
    /// <paramref name="area"/>. <paramref name="toDevice"/> maps drawing
    /// coordinates to device pixels.</summary>
    public static CanvasCoverage Rasterize(Rectangle area, Matrix4x4 toDevice, IntersectionRule rule, Action<DrawingCanvas> draw)
    {
        var alpha = new byte[area.Width * area.Height];
        if (alpha.Length == 0)
        {
            return new CanvasCoverage(area, alpha);
        }

        using var mask = new Image<L8>(area.Width, area.Height);
        var options = new DrawingOptions
        {
            Transform = toDevice * Matrix4x4.CreateTranslation(-area.X, -area.Y, 0),
            IntersectionRule = rule,
        };
        mask.Mutate(context => context.Paint(canvas =>
        {
            canvas.Save(options);
            draw(canvas);
            canvas.Restore();
        }));
        mask.CopyPixelDataTo(alpha);
        return new CanvasCoverage(area, alpha);
    }

    public static CanvasCoverage Fill(Rectangle area, IPath path, IntersectionRule rule) =>
        Rasterize(area, Matrix4x4.Identity, rule, canvas => canvas.Fill(Brushes.Solid(Color.White), path));

    /// <summary>The device pixels that <paramref name="bounds"/> touches, as a
    /// whole-pixel rectangle inside <paramref name="limit"/>.</summary>
    public static Rectangle PixelArea(RectangleF bounds, Rectangle limit)
    {
        if (!float.IsFinite(bounds.Left) || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Top) || !float.IsFinite(bounds.Bottom))
        {
            return limit;
        }

        var left = (int)Math.Max(limit.Left, Math.Floor(bounds.Left) - 1);
        var top = (int)Math.Max(limit.Top, Math.Floor(bounds.Top) - 1);
        var right = (int)Math.Min(limit.Right, Math.Ceiling(bounds.Right) + 1);
        var bottom = (int)Math.Min(limit.Bottom, Math.Ceiling(bounds.Bottom) + 1);
        return right <= left || bottom <= top ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right, bottom);
    }
}
