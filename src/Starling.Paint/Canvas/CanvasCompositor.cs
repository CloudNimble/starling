// SPDX-License-Identifier: Apache-2.0
using SixLabors.ImageSharp;
using Starling.Common.Canvas;

namespace Starling.Paint.Canvas;

/// <summary>Premultiplied RGBA source pixels over a device-pixel rectangle,
/// four floats in 0..1 per pixel.</summary>
internal sealed class CanvasLayer(Rectangle area, float[] pixels)
{
    public Rectangle Area { get; } = area;

    public float[] Pixels { get; } = pixels;

    public static CanvasLayer Empty(Rectangle area) => new(area, new float[area.Width * area.Height * 4]);
}

/// <summary>
/// Composites a source layer onto a straight-alpha RGBA bitmap with the
/// Porter-Duff operators and blend modes of the Compositing standard, then
/// applies global alpha and the clip.
/// </summary>
internal static class CanvasCompositor
{
    /// <summary>Operators that change destination pixels where the source is
    /// transparent, so they apply to the whole bitmap.</summary>
    public static bool IsUnbounded(CanvasCompositeOperation op) =>
        op is CanvasCompositeOperation.Copy or CanvasCompositeOperation.SourceIn or CanvasCompositeOperation.SourceOut
            or CanvasCompositeOperation.DestinationIn or CanvasCompositeOperation.DestinationAtop;

    public static void Composite(byte[] target, int width, int height, CanvasLayer layer, CanvasCompositeOperation op, double globalAlpha, CanvasClip? clip)
    {
        var area = IsUnbounded(op) ? new Rectangle(0, 0, width, height) : Rectangle.Intersect(layer.Area, new Rectangle(0, 0, width, height));
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        var ga = (float)globalAlpha;
        var clipCoverage = clip is null ? default : clip.Coverage.Span;
        var src = layer.Pixels;
        var la = layer.Area;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var keep = clip is null ? 1f : clipCoverage[y * width + x] / 255f;
                if (keep <= 0)
                {
                    continue;
                }

                float sr = 0, sg = 0, sb = 0, sa = 0;
                if (la.Contains(x, y))
                {
                    var s = ((y - la.Y) * la.Width + (x - la.X)) * 4;
                    sr = src[s] * ga;
                    sg = src[s + 1] * ga;
                    sb = src[s + 2] * ga;
                    sa = src[s + 3] * ga;
                }

                var d = (y * width + x) * 4;
                var da = target[d + 3] / 255f;
                var dr = target[d] / 255f * da;
                var dg = target[d + 1] / 255f * da;
                var db = target[d + 2] / 255f * da;

                Blend(op, sr, sg, sb, sa, dr, dg, db, da, out var rr, out var rg, out var rb, out var ra);
                if (keep < 1)
                {
                    rr = dr + (rr - dr) * keep;
                    rg = dg + (rg - dg) * keep;
                    rb = db + (rb - db) * keep;
                    ra = da + (ra - da) * keep;
                }

                Store(target, d, rr, rg, rb, ra);
            }
        }
    }

    /// <summary>Writes premultiplied floats as straight-alpha bytes.</summary>
    public static void Store(byte[] target, int offset, float r, float g, float b, float a)
    {
        a = Math.Clamp(a, 0f, 1f);
        var alpha = (byte)MathF.Round(a * 255f);
        if (alpha == 0)
        {
            target[offset] = target[offset + 1] = target[offset + 2] = target[offset + 3] = 0;
            return;
        }

        target[offset] = ToByte(r / a);
        target[offset + 1] = ToByte(g / a);
        target[offset + 2] = ToByte(b / a);
        target[offset + 3] = alpha;
    }

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);

    private static void Blend(CanvasCompositeOperation op, float sr, float sg, float sb, float sa, float dr, float dg, float db, float da,
        out float r, out float g, out float b, out float a)
    {
        float fa, fb;
        switch (op)
        {
            case CanvasCompositeOperation.SourceOver: fa = 1; fb = 1 - sa; break;
            case CanvasCompositeOperation.SourceIn: fa = da; fb = 0; break;
            case CanvasCompositeOperation.SourceOut: fa = 1 - da; fb = 0; break;
            case CanvasCompositeOperation.SourceAtop: fa = da; fb = 1 - sa; break;
            case CanvasCompositeOperation.DestinationOver: fa = 1 - da; fb = 1; break;
            case CanvasCompositeOperation.DestinationIn: fa = 0; fb = sa; break;
            case CanvasCompositeOperation.DestinationOut: fa = 0; fb = 1 - sa; break;
            case CanvasCompositeOperation.DestinationAtop: fa = 1 - da; fb = sa; break;
            case CanvasCompositeOperation.Lighter:
                r = Math.Min(1, sr + dr);
                g = Math.Min(1, sg + dg);
                b = Math.Min(1, sb + db);
                a = Math.Min(1, sa + da);
                return;
            case CanvasCompositeOperation.Copy: fa = 1; fb = 0; break;
            case CanvasCompositeOperation.Xor: fa = 1 - da; fb = 1 - sa; break;
            default:
                BlendMode(op, sr, sg, sb, sa, dr, dg, db, da, out r, out g, out b, out a);
                return;
        }

        r = sr * fa + dr * fb;
        g = sg * fa + dg * fb;
        b = sb * fa + db * fb;
        a = sa * fa + da * fb;
    }

    // Compositing 1 §5.8 with source-over: co = cs(1 - ab) + cb(1 - as) + as·ab·B(Cb, Cs).
    private static void BlendMode(CanvasCompositeOperation op, float sr, float sg, float sb, float sa, float dr, float dg, float db, float da,
        out float r, out float g, out float b, out float a)
    {
        a = sa + da * (1 - sa);
        if (sa <= 0 || da <= 0)
        {
            r = sr + dr * (1 - sa);
            g = sg + dg * (1 - sa);
            b = sb + db * (1 - sa);
            return;
        }

        float csr = sr / sa, csg = sg / sa, csb = sb / sa;
        float cbr = dr / da, cbg = dg / da, cbb = db / da;
        float br, bg, bb;
        switch (op)
        {
            case CanvasCompositeOperation.Hue:
                SetLum(SetSat((csr, csg, csb), Sat(cbr, cbg, cbb)), Lum(cbr, cbg, cbb), out br, out bg, out bb);
                break;
            case CanvasCompositeOperation.Saturation:
                SetLum(SetSat((cbr, cbg, cbb), Sat(csr, csg, csb)), Lum(cbr, cbg, cbb), out br, out bg, out bb);
                break;
            case CanvasCompositeOperation.Color:
                SetLum((csr, csg, csb), Lum(cbr, cbg, cbb), out br, out bg, out bb);
                break;
            case CanvasCompositeOperation.Luminosity:
                SetLum((cbr, cbg, cbb), Lum(csr, csg, csb), out br, out bg, out bb);
                break;
            default:
                br = Separable(op, cbr, csr);
                bg = Separable(op, cbg, csg);
                bb = Separable(op, cbb, csb);
                break;
        }

        var both = sa * da;
        r = sr * (1 - da) + dr * (1 - sa) + both * br;
        g = sg * (1 - da) + dg * (1 - sa) + both * bg;
        b = sb * (1 - da) + db * (1 - sa) + both * bb;
    }

    private static float Separable(CanvasCompositeOperation op, float cb, float cs) => op switch
    {
        CanvasCompositeOperation.Multiply => cb * cs,
        CanvasCompositeOperation.Screen => cb + cs - cb * cs,
        CanvasCompositeOperation.Overlay => HardLight(cs, cb),
        CanvasCompositeOperation.Darken => Math.Min(cb, cs),
        CanvasCompositeOperation.Lighten => Math.Max(cb, cs),
        CanvasCompositeOperation.ColorDodge => cb == 0 ? 0 : cs >= 1 ? 1 : Math.Min(1, cb / (1 - cs)),
        CanvasCompositeOperation.ColorBurn => cb >= 1 ? 1 : cs <= 0 ? 0 : 1 - Math.Min(1, (1 - cb) / cs),
        CanvasCompositeOperation.HardLight => HardLight(cb, cs),
        CanvasCompositeOperation.SoftLight => SoftLight(cb, cs),
        CanvasCompositeOperation.Difference => Math.Abs(cb - cs),
        CanvasCompositeOperation.Exclusion => cb + cs - 2 * cb * cs,
        _ => cs,
    };

    private static float HardLight(float cb, float cs) =>
        cs <= 0.5f ? cb * 2 * cs : Screen(cb, 2 * cs - 1);

    private static float Screen(float cb, float cs) => cb + cs - cb * cs;

    private static float SoftLight(float cb, float cs)
    {
        if (cs <= 0.5f)
        {
            return cb - (1 - 2 * cs) * cb * (1 - cb);
        }

        var d = cb <= 0.25f ? ((16 * cb - 12) * cb + 4) * cb : MathF.Sqrt(cb);
        return cb + (2 * cs - 1) * (d - cb);
    }

    private static float Lum(float r, float g, float b) => 0.3f * r + 0.59f * g + 0.11f * b;

    private static float Sat(float r, float g, float b) => Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));

    private static void SetLum((float R, float G, float B) c, float l, out float r, out float g, out float b)
    {
        var d = l - Lum(c.R, c.G, c.B);
        r = c.R + d;
        g = c.G + d;
        b = c.B + d;
        var lum = Lum(r, g, b);
        var n = Math.Min(r, Math.Min(g, b));
        var x = Math.Max(r, Math.Max(g, b));
        if (n < 0)
        {
            r = lum + (r - lum) * lum / (lum - n);
            g = lum + (g - lum) * lum / (lum - n);
            b = lum + (b - lum) * lum / (lum - n);
        }

        if (x > 1)
        {
            r = lum + (r - lum) * (1 - lum) / (x - lum);
            g = lum + (g - lum) * (1 - lum) / (x - lum);
            b = lum + (b - lum) * (1 - lum) / (x - lum);
        }
    }

    private static (float R, float G, float B) SetSat((float R, float G, float B) c, float s)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        var min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max <= min)
        {
            return (0, 0, 0);
        }

        float Scale(float v) => v == max ? s : v == min ? 0 : (v - min) * s / (max - min);
        return (Scale(c.R), Scale(c.G), Scale(c.B));
    }
}
