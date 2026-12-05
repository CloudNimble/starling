// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Dom;
using Starling.Dom.Svg;

namespace Starling.Css.Svg;

/// <summary>The SVG_TRANSFORM_* constants of <c>SVGTransform</c>.</summary>
public enum SvgTransformType : ushort
{
    Unknown = 0,
    Matrix = 1,
    Translate = 2,
    Scale = 3,
    Rotate = 4,
    SkewX = 5,
    SkewY = 6,
}

/// <summary>
/// One SVG transform function: its type, the 2D matrix [a b c d e f] it
/// stands for, and for <c>rotate</c>, <c>skewX</c> and <c>skewY</c> the angle
/// in degrees. A rotation also keeps its center. Only the factories create
/// one, so the matrix always agrees with the type and parameters.
/// </summary>
public readonly record struct SvgTransformValue
{
    private SvgTransformValue(SvgTransformType type, double a, double b, double c, double d, double e, double f)
    {
        Type = type;
        A = a;
        B = b;
        C = c;
        D = d;
        E = e;
        F = f;
    }

    public SvgTransformType Type { get; }

    public double A { get; }

    public double B { get; }

    public double C { get; }

    public double D { get; }

    public double E { get; }

    public double F { get; }

    /// <summary>The angle of a rotate, skewX or skewY in degrees; 0 for others.</summary>
    public double Angle { get; private init; }

    public double CenterX { get; private init; }

    public double CenterY { get; private init; }

    public static SvgTransformValue Identity { get; } = Matrix(1, 0, 0, 1, 0, 0);

    public static SvgTransformValue Matrix(double a, double b, double c, double d, double e, double f) =>
        new(SvgTransformType.Matrix, a, b, c, d, e, f);

    public static SvgTransformValue Translate(double tx, double ty) => new(SvgTransformType.Translate, 1, 0, 0, 1, tx, ty);

    public static SvgTransformValue Scale(double sx, double sy) => new(SvgTransformType.Scale, sx, 0, 0, sy, 0, 0);

    /// <summary>rotate(angle cx cy): translate(cx, cy) rotate(angle) translate(-cx, -cy).</summary>
    public static SvgTransformValue Rotate(double angle, double cx, double cy)
    {
        double radians = angle * Math.PI / 180;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        return new SvgTransformValue(SvgTransformType.Rotate, cos, sin, -sin, cos, cx - (cos * cx) + (sin * cy), cy - (sin * cx) - (cos * cy))
        {
            Angle = angle,
            CenterX = cx,
            CenterY = cy,
        };
    }

    public static SvgTransformValue SkewX(double angle) =>
        new(SvgTransformType.SkewX, 1, 0, Math.Tan(angle * Math.PI / 180), 1, 0, 0) { Angle = angle };

    public static SvgTransformValue SkewY(double angle) =>
        new(SvgTransformType.SkewY, 1, Math.Tan(angle * Math.PI / 180), 0, 1, 0, 0) { Angle = angle };

    /// <summary>The transform function text, as browsers write it.</summary>
    public string Serialize() => Type switch
    {
        SvgTransformType.Translate => $"translate({N(E)} {N(F)})",
        SvgTransformType.Scale => $"scale({N(A)} {N(D)})",
        SvgTransformType.Rotate when CenterX == 0 && CenterY == 0 => $"rotate({N(Angle)})",
        SvgTransformType.Rotate => $"rotate({N(Angle)} {N(CenterX)} {N(CenterY)})",
        SvgTransformType.SkewX => $"skewX({N(Angle)})",
        SvgTransformType.SkewY => $"skewY({N(Angle)})",
        _ => $"matrix({N(A)} {N(B)} {N(C)} {N(D)} {N(E)} {N(F)})",
    };

    private static string N(double value) => SvgValueParser.FormatNumber((float)value);
}

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/coords.html#InterfaceSVGTransform">SVG 2 §8.14.2</see>
/// <c>SVGTransform</c>: a detached transform, or an item of a reflected
/// transform list. <see cref="Matrix"/> is live: changing it makes this a
/// matrix transform.
/// </summary>
public sealed class SvgTransform
{
    private SvgTransformValue _value;
    private SvgValueOwner? _owner;
    private bool _readOnly;

    /// <summary>A detached identity matrix transform.</summary>
    public SvgTransform() : this(SvgTransformValue.Identity)
    {
    }

    internal SvgTransform(SvgTransformValue value)
    {
        _value = value;
        Matrix = new DomMatrix(AbstractMatrix.Identity) { Reflection = new MatrixReflection(this) };
        Matrix.Assign2D(value.A, value.B, value.C, value.D, value.E, value.F);
    }

    public ushort Type => (ushort)_value.Type;

    public DomMatrix Matrix { get; }

    public float Angle => (float)_value.Angle;

    internal SvgTransformValue Current
    {
        get => _value;
        set
        {
            _value = value;
            Matrix.Assign2D(value.A, value.B, value.C, value.D, value.E, value.F);
        }
    }

    internal bool IsDetached => _owner is null;

    /// <summary>Takes the 2D components of <paramref name="matrix"/>, which
    /// the caller validated as a <c>DOMMatrix2DInit</c>.</summary>
    public void SetMatrix(AbstractMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var m = matrix.Elements;
        Set(SvgTransformValue.Matrix(m[0], m[1], m[4], m[5], m[12], m[13]));
    }

    public void SetTranslate(float tx, float ty) => Set(SvgTransformValue.Translate(tx, ty));

    public void SetScale(float sx, float sy) => Set(SvgTransformValue.Scale(sx, sy));

    public void SetRotate(float angle, float cx, float cy) => Set(SvgTransformValue.Rotate(angle, cx, cy));

    public void SetSkewX(float angle) => Set(SvgTransformValue.SkewX(angle));

    public void SetSkewY(float angle) => Set(SvgTransformValue.SkewY(angle));

    internal void Attach(SvgValueOwner owner, bool readOnly)
    {
        _owner = owner;
        _readOnly = readOnly;
    }

    internal void Detach()
    {
        _owner = null;
        _readOnly = false;
    }

    internal SvgTransform Copy() => new(_value);

    private void Set(SvgTransformValue value)
    {
        ThrowIfReadOnly();
        Current = value;
        _owner?.Reserialize();
    }

    private void ThrowIfReadOnly()
    {
        if (_readOnly)
        {
            throw DomException.Create("NoModificationAllowedError", "The transform is read only.");
        }
    }

    private sealed class MatrixReflection(SvgTransform transform) : GeometryReflection
    {
        internal override void CheckWritable() => transform.ThrowIfReadOnly();

        internal override void Changed()
        {
            var m = transform.Matrix;
            transform._value = SvgTransformValue.Matrix(m.A, m.B, m.C, m.D, m.E, m.F);
            transform._owner?.Reserialize();
        }
    }
}
