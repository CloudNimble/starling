// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;

namespace Starling.Css.Transforms;

/// <summary>
/// Interpolation, addition and accumulation of the transform properties per
/// CSS Transforms 1 and 2. Inputs are computed values, keyframe values or
/// <c>none</c>; results are typed values. A pair that cannot interpolate
/// returns null so the caller switches discretely.
/// </summary>
public static class TransformInterpolation
{
    private static readonly CssKeyword None = new("none");

    /// <summary>
    /// CSS Transforms 2 "Interpolation of Transforms": <c>none</c> is an empty
    /// list, the shorter list is padded with identity functions, functions with
    /// a common primitive interpolate pairwise, and the rest of both lists
    /// from the first mismatch interpolates as matrices.
    /// </summary>
    public static CssValue? InterpolateTransform(CssValue from, CssValue to, double progress)
    {
        var a = ListOrEmpty(from, out var aValid);
        var b = ListOrEmpty(to, out var bValid);
        if (!aValid || !bValid)
        {
            return null;
        }

        if (a.Count == 0 && b.Count == 0)
        {
            return None;
        }

        var count = Math.Max(a.Count, b.Count);
        var result = new List<TransformFunction>(count);
        for (var i = 0; i < count; i++)
        {
            var fa = i < a.Count ? a[i] : IdentityOf(b[i]);
            var fb = i < b.Count ? b[i] : IdentityOf(a[i]);
            if (TryInterpolateFunction(fa, fb, progress, out var blended))
            {
                result.Add(blended);
                continue;
            }

            var restA = Remainder(a, b, i);
            var restB = Remainder(b, a, i);
            if (MatrixBlend(restA, restB, progress) is not { } matrix)
            {
                return null;
            }

            result.Add(matrix);
            break;
        }

        return new TransformList(result);
    }

    /// <summary>CSS Transforms 2 addition: the lists concatenate.</summary>
    public static CssValue? AddTransform(CssValue underlying, CssValue value)
    {
        var a = ListOrEmpty(underlying, out var aValid);
        var b = ListOrEmpty(value, out var bValid);
        if (!aValid || !bValid)
        {
            return null;
        }

        return a.Count + b.Count == 0 ? None : new TransformList([.. a, .. b]);
    }

    /// <summary>
    /// CSS Transforms 2 accumulation: lists whose functions match pairwise add
    /// each argument; any other pair concatenates as addition does.
    /// </summary>
    public static CssValue? AccumulateTransform(CssValue underlying, CssValue value)
    {
        var a = ListOrEmpty(underlying, out var aValid);
        var b = ListOrEmpty(value, out var bValid);
        if (!aValid || !bValid)
        {
            return null;
        }

        if (a.Count == b.Count && a.Count > 0)
        {
            var sum = new TransformFunction[a.Count];
            var matched = true;
            for (var i = 0; i < a.Count && matched; i++)
            {
                matched = TryAccumulateFunction(a[i], b[i], out sum[i]!);
            }

            if (matched)
            {
                return new TransformList(sum);
            }
        }

        return AddTransform(underlying, value);
    }

    /// <summary>Interpolates <c>translate</c>; <c>none</c> acts as <c>0px 0px 0px</c>.</summary>
    public static CssValue? InterpolateTranslate(CssValue from, CssValue to, double p)
    {
        if (!TryTranslate(from, out var a) || !TryTranslate(to, out var b))
        {
            return null;
        }

        if (a is null && b is null)
        {
            return None;
        }

        a ??= new TranslateValue(LengthPercentage.Zero, LengthPercentage.Zero, CssLength.Zero);
        b ??= new TranslateValue(LengthPercentage.Zero, LengthPercentage.Zero, CssLength.Zero);
        return new TranslateValue(Lerp(a.X, b.X, p), Lerp(a.Y, b.Y, p), Lerp(a.Z, b.Z, p));
    }

    /// <summary>Adds <c>translate</c> values component-wise.</summary>
    public static CssValue? AddTranslate(CssValue underlying, CssValue value)
    {
        if (!TryTranslate(underlying, out var a) || !TryTranslate(value, out var b))
        {
            return null;
        }

        if (a is null || b is null)
        {
            return (CssValue?)a ?? (CssValue?)b ?? None;
        }

        return new TranslateValue(Sum(a.X, b.X), Sum(a.Y, b.Y), new CssLength(Px(a.Z) + Px(b.Z), CssLengthUnit.Px));
    }

    /// <summary>Interpolates <c>scale</c>; <c>none</c> acts as <c>1 1 1</c>.</summary>
    public static CssValue? InterpolateScale(CssValue from, CssValue to, double p)
    {
        if (!TryScale(from, out var a) || !TryScale(to, out var b))
        {
            return null;
        }

        if (a is null && b is null)
        {
            return None;
        }

        a ??= new ScaleValue(1, 1, 1);
        b ??= new ScaleValue(1, 1, 1);
        return new ScaleValue(Lerp(a.X, b.X, p), Lerp(a.Y, b.Y, p), Lerp(a.Z, b.Z, p));
    }

    /// <summary>CSS Transforms 2: scale addition multiplies; accumulation adds the excess over 1.</summary>
    public static CssValue? CombineScale(CssValue underlying, CssValue value, bool accumulate)
    {
        if (!TryScale(underlying, out var a) || !TryScale(value, out var b))
        {
            return null;
        }

        if (a is null || b is null)
        {
            return (CssValue?)a ?? (CssValue?)b ?? None;
        }

        return accumulate
            ? new ScaleValue(a.X + b.X - 1, a.Y + b.Y - 1, a.Z + b.Z - 1)
            : new ScaleValue(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
    }

    /// <summary>
    /// Interpolates <c>rotate</c>. Rotations about one axis interpolate the
    /// angle; others interpolate their quaternions by spherical linear
    /// interpolation. <c>none</c> acts as a zero rotation about the other axis.
    /// </summary>
    public static CssValue? InterpolateRotate(CssValue from, CssValue to, double p)
    {
        if (!TryRotate(from, out var a) || !TryRotate(to, out var b))
        {
            return null;
        }

        if (a is null && b is null)
        {
            return None;
        }

        a ??= b! with { Angle = Degrees(0) };
        b ??= a with { Angle = Degrees(0) };
        if (SameAxis(a, b) || a.Angle.Value == 0 || b.Angle.Value == 0)
        {
            var axis = a.Angle.Value == 0 && !SameAxis(a, b) ? b : a;
            return new RotateValue(axis.AxisX, axis.AxisY, axis.AxisZ, Degrees(Lerp(a.Angle.InDegrees, b.Angle.InDegrees, p)));
        }

        return FromQuaternion(Slerp(ToQuaternion(a), ToQuaternion(b), p));
    }

    /// <summary>Composes two rotations: angles add about a shared axis, otherwise the quaternions multiply.</summary>
    public static CssValue? AddRotate(CssValue underlying, CssValue value)
    {
        if (!TryRotate(underlying, out var a) || !TryRotate(value, out var b))
        {
            return null;
        }

        if (a is null || b is null)
        {
            return (CssValue?)a ?? (CssValue?)b ?? None;
        }

        if (SameAxis(a, b))
        {
            return a with { Angle = Degrees(a.Angle.InDegrees + b.Angle.InDegrees) };
        }

        var (ax, ay, az, aw) = ToQuaternion(a);
        var (bx, by, bz, bw) = ToQuaternion(b);
        return FromQuaternion((
            (aw * bx) + (ax * bw) + (ay * bz) - (az * by),
            (aw * by) - (ax * bz) + (ay * bw) + (az * bx),
            (aw * bz) + (ax * by) - (ay * bx) + (az * bw),
            (aw * bw) - (ax * bx) - (ay * by) - (az * bz)));
    }

    private static IReadOnlyList<TransformFunction> ListOrEmpty(CssValue value, out bool valid)
    {
        valid = true;
        if (TransformParser.IsNone(value))
        {
            return [];
        }

        if (TransformParser.AsList(value) is { } list)
        {
            return list.Functions;
        }

        valid = false;
        return [];
    }

    private static List<TransformFunction> Remainder(IReadOnlyList<TransformFunction> list, IReadOnlyList<TransformFunction> other, int start)
    {
        var rest = new List<TransformFunction>(Math.Max(list.Count, other.Count) - start);
        for (var i = start; i < Math.Max(list.Count, other.Count); i++)
        {
            rest.Add(i < list.Count ? list[i] : IdentityOf(other[i]));
        }

        return rest;
    }

    private static TransformFunction? MatrixBlend(IReadOnlyList<TransformFunction> a, IReadOnlyList<TransformFunction> b, double p)
    {
        var from = new TransformList(a);
        var to = new TransformList(b);
        if (from.NeedsContext || to.NeedsContext)
        {
            return new TransformFunction.Interpolated(from, to, p);
        }

        var ma = from.ToMatrix(TransformContext.Empty);
        var mb = to.ToMatrix(TransformContext.Empty);
        if (!MatrixDecomposition.TryInterpolate(ma, mb, p, out var blended))
        {
            return null;
        }

        return AsFunction(blended);
    }

    private static TransformFunction AsFunction(in TransformMatrix m)
        => m.Is2D
            ? new TransformFunction.Matrix(new Matrix2D(m.M11, m.M12, m.M21, m.M22, m.M41, m.M42))
            : new TransformFunction.Matrix3D(m);

    /// <summary>The identity function with the primitive of <paramref name="function"/>.</summary>
    private static TransformFunction IdentityOf(TransformFunction function) => function switch
    {
        TransformFunction.Translate => new TransformFunction.Translate(LengthPercentage.Zero, LengthPercentage.Zero),
        TransformFunction.Translate3D => new TransformFunction.Translate3D(LengthPercentage.Zero, LengthPercentage.Zero, CssLength.Zero),
        TransformFunction.Scale => new TransformFunction.Scale(1, 1),
        TransformFunction.Scale3D => new TransformFunction.Scale3D(1, 1, 1),
        TransformFunction.Rotate => new TransformFunction.Rotate(Degrees(0)),
        TransformFunction.Rotate3D r => r with { Angle = Degrees(0) },
        TransformFunction.Skew => new TransformFunction.Skew(Degrees(0), Degrees(0)),
        TransformFunction.SkewX => new TransformFunction.SkewX(Degrees(0)),
        TransformFunction.SkewY => new TransformFunction.SkewY(Degrees(0)),
        TransformFunction.Perspective => new TransformFunction.Perspective(null),
        TransformFunction.Matrix => new TransformFunction.Matrix(Matrix2D.Identity),
        _ => new TransformFunction.Matrix3D(TransformMatrix.Identity),
    };

    private static bool TryInterpolateFunction(TransformFunction a, TransformFunction b, double p, out TransformFunction result)
    {
        switch (a, b)
        {
            case (TransformFunction.Translate x, TransformFunction.Translate y):
                result = new TransformFunction.Translate(Lerp(x.X, y.X, p), Lerp(x.Y, y.Y, p));
                return true;
            case (TransformFunction.Translate or TransformFunction.Translate3D, TransformFunction.Translate or TransformFunction.Translate3D):
                {
                    var (ax, ay, az) = Translate3D(a);
                    var (bx, by, bz) = Translate3D(b);
                    result = new TransformFunction.Translate3D(Lerp(ax, bx, p), Lerp(ay, by, p), Lerp(az, bz, p));
                    return true;
                }

            case (TransformFunction.Scale x, TransformFunction.Scale y):
                result = new TransformFunction.Scale(Lerp(x.X, y.X, p), Lerp(x.Y, y.Y, p));
                return true;
            case (TransformFunction.Scale or TransformFunction.Scale3D, TransformFunction.Scale or TransformFunction.Scale3D):
                {
                    var sa = Scale3D(a);
                    var sb = Scale3D(b);
                    result = new TransformFunction.Scale3D(Lerp(sa.X, sb.X, p), Lerp(sa.Y, sb.Y, p), Lerp(sa.Z, sb.Z, p));
                    return true;
                }

            case (TransformFunction.Rotate x, TransformFunction.Rotate y):
                result = new TransformFunction.Rotate(Degrees(Lerp(x.Angle.InDegrees, y.Angle.InDegrees, p)));
                return true;
            case (TransformFunction.Rotate or TransformFunction.Rotate3D, TransformFunction.Rotate or TransformFunction.Rotate3D):
                {
                    var ra = Rotate3D(a);
                    var rb = Rotate3D(b);
                    var va = new RotateValue(ra.X, ra.Y, ra.Z, ra.Angle);
                    var vb = new RotateValue(rb.X, rb.Y, rb.Z, rb.Angle);
                    if (SameAxis(va, vb) || ra.Angle.Value == 0 || rb.Angle.Value == 0)
                    {
                        var axis = ra.Angle.Value == 0 && !SameAxis(va, vb) ? rb : ra;
                        result = axis with { Angle = Degrees(Lerp(ra.Angle.InDegrees, rb.Angle.InDegrees, p)) };
                        return true;
                    }

                    // Rotations about different axes interpolate as matrices.
                    if (MatrixDecomposition.TryInterpolate(ra.ToMatrix(TransformContext.Empty), rb.ToMatrix(TransformContext.Empty), p, out var blended))
                    {
                        result = AsFunction(blended);
                        return true;
                    }

                    break;
                }

            case (TransformFunction.SkewX x, TransformFunction.SkewX y):
                result = new TransformFunction.SkewX(Degrees(Lerp(x.Angle.InDegrees, y.Angle.InDegrees, p)));
                return true;
            case (TransformFunction.SkewY x, TransformFunction.SkewY y):
                result = new TransformFunction.SkewY(Degrees(Lerp(x.Angle.InDegrees, y.Angle.InDegrees, p)));
                return true;
            case (TransformFunction.Skew or TransformFunction.SkewX or TransformFunction.SkewY, TransformFunction.Skew or TransformFunction.SkewX or TransformFunction.SkewY):
                {
                    var (kax, kay) = SkewAngles(a);
                    var (kbx, kby) = SkewAngles(b);
                    result = new TransformFunction.Skew(Degrees(Lerp(kax, kbx, p)), Degrees(Lerp(kay, kby, p)));
                    return true;
                }

            case (TransformFunction.Perspective or TransformFunction.Matrix or TransformFunction.Matrix3D,
                  TransformFunction.Perspective or TransformFunction.Matrix or TransformFunction.Matrix3D)
                when a.GetType() == b.GetType() || (a is not TransformFunction.Perspective && b is not TransformFunction.Perspective):
                if (MatrixDecomposition.TryInterpolate(a.ToMatrix(TransformContext.Empty), b.ToMatrix(TransformContext.Empty), p, out var m))
                {
                    result = AsFunction(m);
                    return true;
                }

                break;
        }

        result = null!;
        return false;
    }

    private static bool TryAccumulateFunction(TransformFunction a, TransformFunction b, out TransformFunction result)
    {
        switch (a, b)
        {
            case (TransformFunction.Translate x, TransformFunction.Translate y):
                result = new TransformFunction.Translate(Sum(x.X, y.X), Sum(x.Y, y.Y));
                return true;
            case (TransformFunction.Translate3D x, TransformFunction.Translate3D y):
                result = new TransformFunction.Translate3D(Sum(x.X, y.X), Sum(x.Y, y.Y), new CssLength(Px(x.Z) + Px(y.Z), CssLengthUnit.Px));
                return true;
            case (TransformFunction.Scale x, TransformFunction.Scale y):
                result = new TransformFunction.Scale(x.X + y.X - 1, x.Y + y.Y - 1);
                return true;
            case (TransformFunction.Scale3D x, TransformFunction.Scale3D y):
                result = new TransformFunction.Scale3D(x.X + y.X - 1, x.Y + y.Y - 1, x.Z + y.Z - 1);
                return true;
            case (TransformFunction.Rotate x, TransformFunction.Rotate y):
                result = new TransformFunction.Rotate(Degrees(x.Angle.InDegrees + y.Angle.InDegrees));
                return true;
            case (TransformFunction.Rotate3D x, TransformFunction.Rotate3D y)
                when SameAxis(new RotateValue(x.X, x.Y, x.Z, x.Angle), new RotateValue(y.X, y.Y, y.Z, y.Angle)):
                result = x with { Angle = Degrees(x.Angle.InDegrees + y.Angle.InDegrees) };
                return true;
            case (TransformFunction.Skew x, TransformFunction.Skew y):
                result = new TransformFunction.Skew(Degrees(x.X.InDegrees + y.X.InDegrees), Degrees(x.Y.InDegrees + y.Y.InDegrees));
                return true;
            case (TransformFunction.SkewX x, TransformFunction.SkewX y):
                result = new TransformFunction.SkewX(Degrees(x.Angle.InDegrees + y.Angle.InDegrees));
                return true;
            case (TransformFunction.SkewY x, TransformFunction.SkewY y):
                result = new TransformFunction.SkewY(Degrees(x.Angle.InDegrees + y.Angle.InDegrees));
                return true;
            default:
                result = null!;
                return false;
        }
    }

    private static (LengthPercentage X, LengthPercentage Y, CssLength Z) Translate3D(TransformFunction f) => f switch
    {
        TransformFunction.Translate t => (t.X, t.Y, CssLength.Zero),
        TransformFunction.Translate3D t => (t.X, t.Y, t.Z),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    private static (double X, double Y, double Z) Scale3D(TransformFunction f) => f switch
    {
        TransformFunction.Scale s => (s.X, s.Y, 1),
        TransformFunction.Scale3D s => (s.X, s.Y, s.Z),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    private static TransformFunction.Rotate3D Rotate3D(TransformFunction f) => f switch
    {
        TransformFunction.Rotate r => new TransformFunction.Rotate3D(0, 0, 1, r.Angle),
        TransformFunction.Rotate3D r => r,
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    private static (double X, double Y) SkewAngles(TransformFunction f) => f switch
    {
        TransformFunction.Skew k => (k.X.InDegrees, k.Y.InDegrees),
        TransformFunction.SkewX k => (k.Angle.InDegrees, 0),
        TransformFunction.SkewY k => (0, k.Angle.InDegrees),
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    private static bool TryTranslate(CssValue value, out TranslateValue? result)
    {
        result = TransformParser.AsTranslate(value);
        return result is not null || TransformParser.IsNone(value);
    }

    private static bool TryScale(CssValue value, out ScaleValue? result)
    {
        result = TransformParser.AsScale(value);
        return result is not null || TransformParser.IsNone(value);
    }

    private static bool TryRotate(CssValue value, out RotateValue? result)
    {
        result = TransformParser.AsRotate(value);
        return result is not null || TransformParser.IsNone(value);
    }

    private static bool SameAxis(RotateValue a, RotateValue b)
    {
        var la = Math.Sqrt((a.AxisX * a.AxisX) + (a.AxisY * a.AxisY) + (a.AxisZ * a.AxisZ));
        var lb = Math.Sqrt((b.AxisX * b.AxisX) + (b.AxisY * b.AxisY) + (b.AxisZ * b.AxisZ));
        if (la == 0 || lb == 0)
        {
            return la == lb;
        }

        const double Epsilon = 1e-9;
        return Math.Abs((a.AxisX / la) - (b.AxisX / lb)) < Epsilon
            && Math.Abs((a.AxisY / la) - (b.AxisY / lb)) < Epsilon
            && Math.Abs((a.AxisZ / la) - (b.AxisZ / lb)) < Epsilon;
    }

    private static (double X, double Y, double Z, double W) ToQuaternion(RotateValue r)
    {
        var length = Math.Sqrt((r.AxisX * r.AxisX) + (r.AxisY * r.AxisY) + (r.AxisZ * r.AxisZ));
        if (length == 0)
        {
            return (0, 0, 0, 1);
        }

        var (sin, cos) = Math.SinCos(r.Angle.InRadians / 2);
        return (r.AxisX / length * sin, r.AxisY / length * sin, r.AxisZ / length * sin, cos);
    }

    private static RotateValue FromQuaternion((double X, double Y, double Z, double W) q)
    {
        var w = Math.Clamp(q.W, -1, 1);
        var angle = 2 * Math.Acos(w);
        var sin = Math.Sqrt(1 - (w * w));
        if (sin < 1e-12)
        {
            return new RotateValue(0, 0, 1, Degrees(0));
        }

        return new RotateValue(q.X / sin, q.Y / sin, q.Z / sin, Degrees(angle * 180 / Math.PI));
    }

    private static (double X, double Y, double Z, double W) Slerp((double X, double Y, double Z, double W) a, (double X, double Y, double Z, double W) b, double p)
    {
        var product = Math.Clamp((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W), -1, 1);
        if (Math.Abs(product) == 1)
        {
            return a;
        }

        var theta = Math.Acos(product);
        var w = Math.Sin(p * theta) / Math.Sqrt(1 - (product * product));
        var ka = Math.Cos(p * theta) - (product * w);
        return ((a.X * ka) + (b.X * w), (a.Y * ka) + (b.Y * w), (a.Z * ka) + (b.Z * w), (a.W * ka) + (b.W * w));
    }

    private static CssAngle Degrees(double value) => new(value, CssAngleUnit.Degrees);

    private static double Lerp(double a, double b, double p) => a + ((b - a) * p);

    private static CssLength Lerp(CssLength a, CssLength b, double p)
        => a.Unit == b.Unit
            ? new CssLength(Lerp(a.Value, b.Value, p), a.Unit)
            : new CssLength(Lerp(Px(a), Px(b), p), CssLengthUnit.Px);

    private static double Px(CssLength length) => TransformContext.Empty.ToPx(length);

    /// <summary>
    /// Interpolates two length-percentages: like kinds stay that kind, and a
    /// length with a percentage becomes the <c>calc()</c> sum of both weighted parts.
    /// </summary>
    private static LengthPercentage Lerp(LengthPercentage a, LengthPercentage b, double p)
    {
        switch (a, b)
        {
            case (LengthPercentage.Fixed x, LengthPercentage.Fixed y):
                return new LengthPercentage.Fixed(Lerp(x.Length, y.Length, p));
            case (LengthPercentage.Percent x, LengthPercentage.Percent y):
                return new LengthPercentage.Percent(Lerp(x.Value, y.Value, p));
            default:
                return new LengthPercentage.Mixed(new CssCalc(new CalcBinary(
                    CalcOperator.Add, Weighted(a, 1 - p), Weighted(b, p), NumericType.LengthPercentage)));
        }
    }

    private static LengthPercentage Sum(LengthPercentage a, LengthPercentage b)
    {
        switch (a, b)
        {
            case (LengthPercentage.Fixed x, LengthPercentage.Fixed y) when x.Length.Unit == y.Length.Unit:
                return new LengthPercentage.Fixed(new CssLength(x.Length.Value + y.Length.Value, x.Length.Unit));
            case (LengthPercentage.Percent x, LengthPercentage.Percent y):
                return new LengthPercentage.Percent(x.Value + y.Value);
            default:
                return new LengthPercentage.Mixed(new CssCalc(new CalcBinary(
                    CalcOperator.Add, Weighted(a, 1), Weighted(b, 1), NumericType.LengthPercentage)));
        }
    }

    private static CalcNode Weighted(LengthPercentage value, double weight)
    {
        CalcNode node = value switch
        {
            LengthPercentage.Fixed f => new CalcLength(f.Length.Value, f.Length.Unit),
            LengthPercentage.Percent pct => new CalcPercentage(pct.Value),
            LengthPercentage.Mixed m => m.Calc.Expression,
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };
        return weight == 1 ? node : new CalcBinary(CalcOperator.Multiply, node, new CalcNumber(weight), node.Type);
    }
}
