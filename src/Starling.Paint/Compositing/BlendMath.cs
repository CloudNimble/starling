// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Starling.Paint.DisplayList;

namespace Starling.Paint.Compositing;

/// <summary>
/// Blends a source over a backdrop and composites the result source-over, per
/// the general formula of Compositing and Blending 1
/// (https://www.w3.org/TR/compositing-1/#generalformula) with the blend
/// functions of its §10. Colors are premultiplied
/// RGBA in 0..1, with red, green, blue and alpha in X, Y, Z and W. CSS painting
/// and the canvas 2D context share this code.
/// </summary>
internal static class BlendMath
{
    /// <summary>Composites one pixel. Use <see cref="CompositeRow"/> for runs
    /// of pixels that share a mode.</summary>
    public static Vector4 Composite(BlendMode mode, Vector4 source, Vector4 backdrop) => mode switch
    {
        BlendMode.Normal => SourceOver.Composite(source, backdrop),
        BlendMode.Multiply => Blended<Multiply>.Composite(source, backdrop),
        BlendMode.Screen => Blended<Screen>.Composite(source, backdrop),
        BlendMode.Overlay => Blended<Overlay>.Composite(source, backdrop),
        BlendMode.Darken => Blended<Darken>.Composite(source, backdrop),
        BlendMode.Lighten => Blended<Lighten>.Composite(source, backdrop),
        BlendMode.ColorDodge => Blended<ColorDodge>.Composite(source, backdrop),
        BlendMode.ColorBurn => Blended<ColorBurn>.Composite(source, backdrop),
        BlendMode.HardLight => Blended<HardLight>.Composite(source, backdrop),
        BlendMode.SoftLight => Blended<SoftLight>.Composite(source, backdrop),
        BlendMode.Difference => Blended<Difference>.Composite(source, backdrop),
        BlendMode.Exclusion => Blended<Exclusion>.Composite(source, backdrop),
        BlendMode.Hue => Blended<Hue>.Composite(source, backdrop),
        BlendMode.Saturation => Blended<Saturation>.Composite(source, backdrop),
        BlendMode.Color => Blended<ColorMode>.Composite(source, backdrop),
        BlendMode.Luminosity => Blended<Luminosity>.Composite(source, backdrop),
        BlendMode.PlusLighter => PlusLighter.Composite(source, backdrop),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    /// <summary>Composites each <paramref name="source"/> pixel onto the
    /// <paramref name="backdrop"/> pixel at the same index, in place. The mode
    /// is resolved once for the whole row.</summary>
    public static void CompositeRow(BlendMode mode, ReadOnlySpan<Vector4> source, Span<Vector4> backdrop)
    {
        switch (mode)
        {
            case BlendMode.Normal: Row<SourceOver>(source, backdrop); break;
            case BlendMode.Multiply: Row<Blended<Multiply>>(source, backdrop); break;
            case BlendMode.Screen: Row<Blended<Screen>>(source, backdrop); break;
            case BlendMode.Overlay: Row<Blended<Overlay>>(source, backdrop); break;
            case BlendMode.Darken: Row<Blended<Darken>>(source, backdrop); break;
            case BlendMode.Lighten: Row<Blended<Lighten>>(source, backdrop); break;
            case BlendMode.ColorDodge: Row<Blended<ColorDodge>>(source, backdrop); break;
            case BlendMode.ColorBurn: Row<Blended<ColorBurn>>(source, backdrop); break;
            case BlendMode.HardLight: Row<Blended<HardLight>>(source, backdrop); break;
            case BlendMode.SoftLight: Row<Blended<SoftLight>>(source, backdrop); break;
            case BlendMode.Difference: Row<Blended<Difference>>(source, backdrop); break;
            case BlendMode.Exclusion: Row<Blended<Exclusion>>(source, backdrop); break;
            case BlendMode.Hue: Row<Blended<Hue>>(source, backdrop); break;
            case BlendMode.Saturation: Row<Blended<Saturation>>(source, backdrop); break;
            case BlendMode.Color: Row<Blended<ColorMode>>(source, backdrop); break;
            case BlendMode.Luminosity: Row<Blended<Luminosity>>(source, backdrop); break;
            case BlendMode.PlusLighter: Row<PlusLighter>(source, backdrop); break;
            default: throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }

    private static void Row<T>(ReadOnlySpan<Vector4> source, Span<Vector4> backdrop)
        where T : struct, ICompositor
    {
        var count = Math.Min(source.Length, backdrop.Length);
        for (var i = 0; i < count; i++)
        {
            backdrop[i] = T.Composite(source[i], backdrop[i]);
        }
    }

    private interface ICompositor
    {
        static abstract Vector4 Composite(Vector4 source, Vector4 backdrop);
    }

    /// <summary>B(Cb, Cs) on non-premultiplied colors in 0..1. The W lane is
    /// ignored.</summary>
    private interface IBlendFunction
    {
        static abstract Vector4 Blend(Vector4 backdrop, Vector4 source);
    }

    private readonly struct SourceOver : ICompositor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Composite(Vector4 source, Vector4 backdrop) => source + backdrop * (1 - source.W);
    }

    private readonly struct PlusLighter : ICompositor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Composite(Vector4 source, Vector4 backdrop) => Vector4.Min(Vector4.One, source + backdrop);
    }

    /// <summary>Source-over after blending, in premultiplied form:
    /// co = cs·(1 − αb) + cb·(1 − αs) + αs·αb·B(Cb, Cs).</summary>
    private readonly struct Blended<TBlend> : ICompositor
        where TBlend : struct, IBlendFunction
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Composite(Vector4 source, Vector4 backdrop)
        {
            var sa = source.W;
            var ba = backdrop.W;

            // A zero alpha has zero premultiplied color, so the floor keeps the
            // division finite without a branch.
            var cs = Vector4.Clamp(source / MathF.Max(sa, MinAlpha), Vector4.Zero, Vector4.One);
            var cb = Vector4.Clamp(backdrop / MathF.Max(ba, MinAlpha), Vector4.Zero, Vector4.One);
            var result = source * (1 - ba) + backdrop * (1 - sa) + TBlend.Blend(cb, cs) * (sa * ba);
            result.W = sa + ba - sa * ba;
            return result;
        }
    }

    private const float MinAlpha = 1e-6f;

    private static readonly Vector4 Half = new(0.5f);
    private static readonly Vector4 Two = new(2f);
    private static readonly Vector4 Epsilon = new(1e-6f);
    private static readonly Vector4 LumaWeights = new(0.3f, 0.59f, 0.11f, 0f);

    /// <summary>Per lane: <paramref name="whenLessOrEqual"/> where
    /// <paramref name="value"/> ≤ <paramref name="threshold"/>, else
    /// <paramref name="otherwise"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 SelectLessOrEqual(Vector4 value, Vector4 threshold, Vector4 whenLessOrEqual, Vector4 otherwise)
        => Vector128.ConditionalSelect(
            Vector128.LessThanOrEqual(value.AsVector128(), threshold.AsVector128()),
            whenLessOrEqual.AsVector128(),
            otherwise.AsVector128()).AsVector4();

    // §10.1 separable blend modes.

    private readonly struct Multiply : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => backdrop * source;
    }

    private readonly struct Screen : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => backdrop + source - backdrop * source;
    }

    private readonly struct Overlay : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => HardLight.Blend(source, backdrop);
    }

    private readonly struct Darken : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => Vector4.Min(backdrop, source);
    }

    private readonly struct Lighten : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => Vector4.Max(backdrop, source);
    }

    private readonly struct ColorDodge : IBlendFunction
    {
        // Cb = 0 gives 0 and Cs = 1 gives 1 through the same expression: the
        // floored divisor turns Cb / 0 into 0 or a value the clamp takes to 1.
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
            => Vector4.Min(Vector4.One, backdrop / Vector4.Max(Vector4.One - source, Epsilon));
    }

    private readonly struct ColorBurn : IBlendFunction
    {
        // Cb = 1 gives 1 and Cs = 0 gives 0 through the same expression.
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
            => Vector4.One - Vector4.Min(Vector4.One, (Vector4.One - backdrop) / Vector4.Max(source, Epsilon));
    }

    private readonly struct HardLight : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
        {
            var doubled = Two * source;
            return SelectLessOrEqual(source, Half,
                backdrop * doubled,
                Screen.Blend(backdrop, doubled - Vector4.One));
        }
    }

    private readonly struct SoftLight : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
        {
            var d = SelectLessOrEqual(backdrop, new Vector4(0.25f),
                ((new Vector4(16f) * backdrop - new Vector4(12f)) * backdrop + new Vector4(4f)) * backdrop,
                Vector4.SquareRoot(backdrop));
            var doubled = Two * source;
            return SelectLessOrEqual(source, Half,
                backdrop - (Vector4.One - doubled) * backdrop * (Vector4.One - backdrop),
                backdrop + (doubled - Vector4.One) * (d - backdrop));
        }
    }

    private readonly struct Difference : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => Vector4.Abs(backdrop - source);
    }

    private readonly struct Exclusion : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => backdrop + source - Two * backdrop * source;
    }

    // §10.2 non-separable blend modes.

    private readonly struct Hue : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
            => SetLum(SetSat(source, Sat(backdrop)), Lum(backdrop));
    }

    private readonly struct Saturation : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source)
            => SetLum(SetSat(backdrop, Sat(source)), Lum(backdrop));
    }

    private readonly struct ColorMode : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => SetLum(source, Lum(backdrop));
    }

    private readonly struct Luminosity : IBlendFunction
    {
        public static Vector4 Blend(Vector4 backdrop, Vector4 source) => SetLum(backdrop, Lum(source));
    }

    private static float Lum(Vector4 c) => Vector4.Dot(c, LumaWeights);

    private static float Max3(Vector4 c) => MathF.Max(c.X, MathF.Max(c.Y, c.Z));

    private static float Min3(Vector4 c) => MathF.Min(c.X, MathF.Min(c.Y, c.Z));

    private static float Sat(Vector4 c) => Max3(c) - Min3(c);

    private static Vector4 SetLum(Vector4 c, float l) => ClipColor(c + new Vector4(l - Lum(c)));

    private static Vector4 ClipColor(Vector4 c)
    {
        var l = Lum(c);
        var n = Min3(c);
        var x = Max3(c);
        if (n < 0)
        {
            c = new Vector4(l) + (c - new Vector4(l)) * (l / (l - n));
        }

        if (x > 1)
        {
            c = new Vector4(l) + (c - new Vector4(l)) * ((1 - l) / (x - l));
        }

        return c;
    }

    /// <summary>Scales the channels so the largest is <paramref name="s"/> and
    /// the smallest is 0, keeping the middle one's relative position.</summary>
    private static Vector4 SetSat(Vector4 c, float s)
    {
        var max = Max3(c);
        var min = Min3(c);
        return max > min ? (c - new Vector4(min)) * (s / (max - min)) : Vector4.Zero;
    }
}
