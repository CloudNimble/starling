// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;

namespace Starling.Paint.Gradients;

/// <summary>
/// Evaluates a CSS gradient (CSS Images 3 §3, CSS Images 4 §3) at a point of
/// its image, the gradient box of <see cref="Width"/> by <see cref="Height"/>
/// CSS px. The colors along the gradient line are baked once into a ramp of
/// premultiplied samples, about one per device pixel of the line.
/// </summary>
internal sealed class GradientShader
{
    private const int MaxRampSize = 4096;

    private readonly CssGradientKind _kind;
    private readonly bool _repeating;

    // Linear: the start point and the unit direction scaled by 1 / line length.
    // Radial: the centre and 1 / radius per axis. Conic: the centre and start angle.
    private readonly double _x0;
    private readonly double _y0;
    private readonly double _ax;
    private readonly double _ay;
    private readonly double _fromTurns;

    private readonly double _first;
    private readonly double _span;
    private readonly PremultipliedColor[] _ramp;

    private GradientShader(CssGradientKind kind, bool repeating, double x0, double y0, double ax, double ay, double fromTurns,
        double first, double span, PremultipliedColor[] ramp, double width, double height)
    {
        _kind = kind;
        _repeating = repeating;
        _x0 = x0;
        _y0 = y0;
        _ax = ax;
        _ay = ay;
        _fromTurns = fromTurns;
        _first = first;
        _span = span;
        _ramp = ramp;
        Width = width;
        Height = height;
    }

    /// <summary>Width in CSS px of the gradient box.</summary>
    public double Width { get; }

    /// <summary>Height in CSS px of the gradient box.</summary>
    public double Height { get; }

    /// <summary>
    /// Prepares <paramref name="gradient"/> for a gradient box of
    /// <paramref name="width"/> by <paramref name="height"/> CSS px painted at
    /// <paramref name="deviceScale"/> device pixels per CSS px. Returns null
    /// when the box is empty or the gradient has fewer than two color stops.
    /// </summary>
    public static GradientShader? Create(CssGradient gradient, double width, double height, double deviceScale)
    {
        if (!(width > 0) || !(height > 0) || gradient.Stops.Count(static s => !s.IsHint) < 2)
        {
            return null;
        }

        double x0, y0, ax, ay, fromTurns = 0, lineLength;
        switch (gradient.Kind)
        {
            case CssGradientKind.Linear:
                {
                    // CSS Images 3 §3.1.1: the gradient line passes through the
                    // centre, and its length makes the corners in the gradient
                    // direction touch the 0% and 100% lines.
                    var angle = LinearAngle(gradient.Line, width, height) * Math.PI / 180;
                    var dx = Math.Sin(angle);
                    var dy = -Math.Cos(angle);
                    lineLength = Math.Abs(width * dx) + Math.Abs(height * dy);
                    x0 = (width / 2) - (dx * lineLength / 2);
                    y0 = (height / 2) - (dy * lineLength / 2);
                    ax = dx / lineLength;
                    ay = dy / lineLength;
                    break;
                }

            case CssGradientKind.Radial:
                {
                    var center = gradient.Position ?? CssGradientPosition.Center;
                    x0 = center.FractionX * width;
                    y0 = center.FractionY * height;
                    var (rx, ry) = RadialRadii(gradient, x0, y0, width, height);
                    lineLength = rx;

                    // CSS Images 3 §3.2.1: a zero-size ending shape paints the
                    // last stop's color; a tiny radius gets the same result.
                    ax = rx > 0 ? 1 / rx : double.PositiveInfinity;
                    ay = ry > 0 ? 1 / ry : double.PositiveInfinity;
                    break;
                }

            default:
                {
                    var center = gradient.Position ?? CssGradientPosition.Center;
                    x0 = center.FractionX * width;
                    y0 = center.FractionY * height;
                    ax = 0;
                    ay = 0;
                    fromTurns = (gradient.Line?.AngleDegrees ?? 0) / 360;
                    lineLength = Math.PI * Math.Max(width, height);
                    break;
                }
        }

        var positions = ResolveStopPositions(gradient.Stops, gradient.Kind == CssGradientKind.Conic ? 1 : lineLength);
        var first = positions[FirstReal(gradient.Stops)];
        var last = positions[LastReal(gradient.Stops)];
        var span = last - first;
        var space = gradient.Interpolation?.ColorSpace ?? GradientColorSpace.Srgb;
        var hue = gradient.Interpolation?.HueMethod ?? HueInterpolationMethod.Shorter;
        var stops = PrepareStops(gradient.Stops, positions, space);

        PremultipliedColor[] ramp;
        if (!(span > 1e-9))
        {
            // CSS Images 3 §3.5: a repeating gradient with no length paints the
            // average color; a plain one switches from the first to the last color.
            ramp = gradient.Repeating ? [Average(stops, space)] : [stops[0].ToSrgb(space), stops[^1].ToSrgb(space)];
            span = 0;
        }
        else
        {
            var size = (int)Math.Clamp(Math.Ceiling(span * lineLength * Math.Max(1, deviceScale)) + 1, 2, MaxRampSize);
            ramp = new PremultipliedColor[size];
            for (var i = 0; i < size; i++)
            {
                ramp[i] = SampleStops(stops, first + (span * i / (size - 1)), space, hue);
            }
        }

        return new GradientShader(gradient.Kind, gradient.Repeating, x0, y0, ax, ay, fromTurns, first, span, ramp, width, height);
    }

    /// <summary>The premultiplied color at (<paramref name="x"/>, <paramref name="y"/>) CSS px from the box origin.</summary>
    public PremultipliedColor Sample(double x, double y)
    {
        double t;
        switch (_kind)
        {
            case CssGradientKind.Linear:
                t = ((x - _x0) * _ax) + ((y - _y0) * _ay);
                break;
            case CssGradientKind.Radial:
                {
                    var dx = (x - _x0) * _ax;
                    var dy = (y - _y0) * _ay;
                    t = double.IsNaN(dx) || double.IsNaN(dy) ? double.PositiveInfinity : Math.Sqrt((dx * dx) + (dy * dy));
                    break;
                }

            default:
                t = (Math.Atan2(x - _x0, _y0 - y) / (2 * Math.PI)) - _fromTurns;
                t -= Math.Floor(t);
                break;
        }

        if (_span == 0)
        {
            return _ramp.Length == 1 || t < _first ? _ramp[0] : _ramp[^1];
        }

        var u = (t - _first) / _span;
        if (_repeating)
        {
            u -= Math.Floor(u);
        }
        else if (!(u > 0))
        {
            return _ramp[0];
        }
        else if (u >= 1)
        {
            return _ramp[^1];
        }

        return _ramp[(int)((u * (_ramp.Length - 1)) + 0.5)];
    }

    /// <summary>
    /// The gradient angle in degrees clockwise from "to top". CSS Images 3
    /// §3.1.1: a corner keyword angles the line so the 50% line joins the two
    /// neighbouring corners.
    /// </summary>
    private static double LinearAngle(CssGradientLine? line, double width, double height)
    {
        if (line is null)
        {
            return 180;
        }

        if (line.AngleDegrees is { } angle)
        {
            return angle;
        }

        if (line.SideX == CssGradientSideX.None || line.SideY == CssGradientSideY.None)
        {
            return line.ToDegrees(width, height);
        }

        var corner = Math.Atan2(height, width) * 180 / Math.PI;
        return (line.SideX, line.SideY) switch
        {
            (CssGradientSideX.Right, CssGradientSideY.Top) => corner,
            (CssGradientSideX.Right, CssGradientSideY.Bottom) => 180 - corner,
            (CssGradientSideX.Left, CssGradientSideY.Bottom) => 180 + corner,
            _ => 360 - corner,
        };
    }

    // CSS Images 3 §3.2.2: the ending shape from the size keyword.
    private static (double Rx, double Ry) RadialRadii(CssGradient gradient, double cx, double cy, double width, double height)
    {
        var left = Math.Abs(cx);
        var right = Math.Abs(width - cx);
        var top = Math.Abs(cy);
        var bottom = Math.Abs(height - cy);
        var closeX = Math.Min(left, right);
        var closeY = Math.Min(top, bottom);
        var farX = Math.Max(left, right);
        var farY = Math.Max(top, bottom);
        if (gradient.Shape == CssRadialShape.Circle)
        {
            var r = gradient.Size switch
            {
                CssRadialSize.ClosestSide => Math.Min(closeX, closeY),
                CssRadialSize.FarthestSide => Math.Max(farX, farY),
                CssRadialSize.ClosestCorner => Math.Sqrt((closeX * closeX) + (closeY * closeY)),
                _ => Math.Sqrt((farX * farX) + (farY * farY)),
            };
            return (r, r);
        }

        return gradient.Size switch
        {
            CssRadialSize.ClosestSide => (closeX, closeY),
            CssRadialSize.FarthestSide => (farX, farY),
            CssRadialSize.ClosestCorner => CornerEllipse(closeX, closeY),
            _ => CornerEllipse(farX, farY),
        };

        // The ellipse through the corner at (dx, dy) with the aspect ratio of
        // the matching side ellipse.
        static (double, double) CornerEllipse(double dx, double dy)
        {
            if (dx <= 0 || dy <= 0)
            {
                return (0, 0);
            }

            var rx = dx * Math.Sqrt(2);
            return (rx, rx * dy / dx);
        }
    }

    private static int FirstReal(IReadOnlyList<CssColorStop> stops)
    {
        for (var i = 0; i < stops.Count; i++)
        {
            if (!stops[i].IsHint)
            {
                return i;
            }
        }

        return 0;
    }

    private static int LastReal(IReadOnlyList<CssColorStop> stops)
    {
        for (var i = stops.Count - 1; i >= 0; i--)
        {
            if (!stops[i].IsHint)
            {
                return i;
            }
        }

        return stops.Count - 1;
    }

    /// <summary>
    /// CSS Images 3 §3.5.3: stop positions as fractions of the gradient line,
    /// unclamped. A missing first or last position is 0 or 1, a position below
    /// an earlier one moves up to it, and runs of missing positions spread
    /// evenly between their neighbours.
    /// </summary>
    private static double[] ResolveStopPositions(IReadOnlyList<CssColorStop> stops, double lineLength)
    {
        var n = stops.Count;
        var positions = new double?[n];
        for (var i = 0; i < n; i++)
        {
            if (stops[i].Position is { } p)
            {
                positions[i] = p.ResolveFraction(lineLength);
            }
        }

        var first = FirstReal(stops);
        var last = LastReal(stops);
        positions[first] ??= 0;
        positions[last] ??= 1;

        var max = double.NegativeInfinity;
        for (var i = 0; i < n; i++)
        {
            if (positions[i] is { } p)
            {
                max = Math.Max(max, p);
                positions[i] = max;
            }
        }

        var result = new double[n];
        var start = 0;
        for (var i = 0; i < n; i++)
        {
            if (positions[i] is not { } p)
            {
                continue;
            }

            var gap = i - start;
            for (var k = start + 1; k < i; k++)
            {
                result[k] = result[start] + ((p - result[start]) * (k - start) / gap);
            }

            result[i] = p;
            start = i;
        }

        return result;
    }

    private readonly record struct SpaceStop(double Position, double C0, double C1, double C2, double Alpha, double? Hint)
    {
        public PremultipliedColor ToSrgb(GradientColorSpace space) => FromSpace(C0, C1, C2, Alpha, space);
    }

    // Converts each color stop into the interpolation space, premultiplied;
    // a transition hint attaches to the stop that follows it.
    private static SpaceStop[] PrepareStops(IReadOnlyList<CssColorStop> stops, double[] positions, GradientColorSpace space)
    {
        var result = new List<SpaceStop>(stops.Count);
        double? hint = null;
        for (var i = 0; i < stops.Count; i++)
        {
            if (stops[i].IsHint)
            {
                hint = result.Count > 0 ? positions[i] : null;
                continue;
            }

            var c = stops[i].Color.ToSrgb();
            var alpha = c.A / 255d;
            var (c0, c1, c2) = ToSpace(c.R / 255d, c.G / 255d, c.B / 255d, space);

            // CSS Color 4 §12.3: interpolate premultiplied; a hue is not premultiplied.
            c0 *= alpha;
            c1 *= alpha;
            if (!GradientInterpolation.IsPolarSpace(space))
            {
                c2 *= alpha;
            }

            result.Add(new SpaceStop(positions[i], c0, c1, c2, alpha, hint));
            hint = null;
        }

        return [.. result];
    }

    private static PremultipliedColor SampleStops(SpaceStop[] stops, double t, GradientColorSpace space, HueInterpolationMethod hueMethod)
    {
        if (t <= stops[0].Position)
        {
            return stops[0].ToSrgb(space);
        }

        for (var i = 1; i < stops.Length; i++)
        {
            var hi = stops[i];
            if (t > hi.Position && i < stops.Length - 1)
            {
                continue;
            }

            var lo = stops[i - 1];
            var span = hi.Position - lo.Position;
            if (!(span > 0))
            {
                return hi.ToSrgb(space);
            }

            var f = Math.Clamp((t - lo.Position) / span, 0, 1);

            // CSS Images 4 §3.5.3: a hint moves the midpoint of the transition
            // to its position.
            if (hi.Hint is { } hint)
            {
                var h = Math.Clamp((hint - lo.Position) / span, 0, 1);
                f = h <= 0 ? 1 : h >= 1 ? (f >= 1 ? 1 : 0) : Math.Pow(f, Math.Log(0.5) / Math.Log(h));
            }

            var alpha = lo.Alpha + ((hi.Alpha - lo.Alpha) * f);
            var c0 = lo.C0 + ((hi.C0 - lo.C0) * f);
            var c1 = lo.C1 + ((hi.C1 - lo.C1) * f);
            var c2 = GradientInterpolation.IsPolarSpace(space)
                ? GradientInterpolation.InterpolateHue(lo.C2, hi.C2, f, hueMethod)
                : lo.C2 + ((hi.C2 - lo.C2) * f);
            return FromSpace(c0, c1, c2, alpha, space);
        }

        return stops[^1].ToSrgb(space);
    }

    private static PremultipliedColor Average(SpaceStop[] stops, GradientColorSpace space)
    {
        double c0 = 0, c1 = 0, c2 = 0, alpha = 0;
        foreach (var s in stops)
        {
            c0 += s.C0;
            c1 += s.C1;
            c2 += s.C2;
            alpha += s.Alpha;
        }

        var n = stops.Length;
        return FromSpace(c0 / n, c1 / n, c2 / n, alpha / n, space);
    }

    // Polar spaces hold (lightness-like, chroma-like, hue) so that the hue is
    // always the third channel.
    private static (double, double, double) ToSpace(double r, double g, double b, GradientColorSpace space)
    {
        switch (space)
        {
            case GradientColorSpace.Oklch:
                {
                    var (l, a, bb) = GradientInterpolation.ToOklab(r, g, b);
                    return (l, Math.Sqrt((a * a) + (bb * bb)), Hue(a, bb));
                }

            case GradientColorSpace.Lch:
                {
                    var (l, a, bb) = GradientInterpolation.ToLab(r, g, b);
                    return (l, Math.Sqrt((a * a) + (bb * bb)), Hue(a, bb));
                }

            case GradientColorSpace.Hsl:
                {
                    var (h, s, l) = GradientInterpolation.RgbToHsl(r, g, b);
                    return (s, l, h);
                }

            case GradientColorSpace.Hwb:
                {
                    var (h, _, _) = GradientInterpolation.RgbToHsl(r, g, b);
                    return (Math.Min(r, Math.Min(g, b)), 1 - Math.Max(r, Math.Max(g, b)), h);
                }

            default:
                return GradientInterpolation.SrgbToSpace(r, g, b, space);
        }

        static double Hue(double a, double b)
        {
            var h = Math.Atan2(b, a) * 180 / Math.PI;
            return h < 0 ? h + 360 : h;
        }
    }

    private static PremultipliedColor FromSpace(double c0, double c1, double c2, double alpha, GradientColorSpace space)
    {
        if (!(alpha > 1e-9))
        {
            return default;
        }

        c0 /= alpha;
        c1 /= alpha;
        if (!GradientInterpolation.IsPolarSpace(space))
        {
            c2 /= alpha;
        }

        var (r, g, b) = space switch
        {
            GradientColorSpace.Oklch => GradientInterpolation.OklabToSrgb(c0, c1 * Math.Cos(c2 * Math.PI / 180), c1 * Math.Sin(c2 * Math.PI / 180)),
            GradientColorSpace.Lch => GradientInterpolation.LabToSrgb(c0, c1 * Math.Cos(c2 * Math.PI / 180), c1 * Math.Sin(c2 * Math.PI / 180)),
            GradientColorSpace.Hsl => GradientInterpolation.HslToRgb(c2, c0, c1),
            GradientColorSpace.Hwb => GradientInterpolation.HwbToRgb(c2, c0, c1),
            _ => GradientInterpolation.SpaceToSrgb(c0, c1, c2, space),
        };
        var a = Math.Clamp(alpha, 0, 1);
        return new PremultipliedColor(
            (float)(Math.Clamp(r, 0, 1) * a),
            (float)(Math.Clamp(g, 0, 1) * a),
            (float)(Math.Clamp(b, 0, 1) * a),
            (float)a);
    }
}

/// <summary>An sRGB color with its channels multiplied by alpha, each 0..1.</summary>
internal readonly record struct PremultipliedColor(float R, float G, float B, float A);
