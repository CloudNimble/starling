// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;

namespace Starling.Css.TypedOm;

/// <summary>CSS Typed OM 1 § 4.5 <c>CSSTransformValue</c>: a &lt;transform-list&gt;.</summary>
public sealed class CssTransformValue : CssStyleValue
{
    private readonly List<CssTransformComponent> _values;

    /// <summary>Throws <see cref="CssTypeError"/> when <paramref name="transforms"/> is empty.</summary>
    public CssTransformValue(IEnumerable<CssTransformComponent> transforms)
    {
        _values = [.. transforms];
        if (_values.Count == 0)
        {
            throw new CssTypeError("A CSSTransformValue needs at least one component.");
        }
    }

    public int Length => _values.Count;

    public IReadOnlyList<CssTransformComponent> Components => _values;

    public CssTransformComponent Item(int index) => _values[index];

    /// <summary>Sets an existing index, or appends at the index equal to the length.</summary>
    /// <exception cref="CssRangeError">The index is past the end.</exception>
    public void SetItem(CssTransformComponent value, int index)
    {
        ArgumentNullException.ThrowIfNull(value);
        if ((uint)index < (uint)_values.Count)
        {
            _values[index] = value;
        }
        else if (index == _values.Count)
        {
            _values.Add(value);
        }
        else
        {
            throw new CssRangeError($"Index {index} is past the end of a CSSTransformValue of length {_values.Count}.");
        }
    }

    public bool Is2D => _values.All(v => v.Is2D);

    /// <summary>Throws <see cref="CssTypeError"/> when a length is not compatible with px.</summary>
    public DomMatrix ToMatrix()
    {
        var matrix = Matrix4.Identity();
        bool is2D = true;
        foreach (var func in _values)
        {
            Matrix4.PostMultiply(matrix, func.Elements());
            is2D &= func.Is2D;
        }

        return new DomMatrix(AbstractMatrix.CreateExact(matrix, is2D));
    }

    internal override string Serialize() => string.Join(" ", _values.Select(v => v.Stringify()));
}

/// <summary>CSS Typed OM 1 <c>CSSTransformComponent</c>: one &lt;transform-function&gt;.</summary>
public abstract class CssTransformComponent
{
    private protected CssTransformComponent(bool is2D)
    {
        Is2DSlot = is2D;
    }

    private protected bool Is2DSlot { get; set; }

    /// <summary>Whether the component is 2D. Skews and perspective ignore writes.</summary>
    public virtual bool Is2D
    {
        get => Is2DSlot;
        set => Is2DSlot = value;
    }

    /// <summary>The equivalent 4x4 matrix, in px, with this component's 2D flag.</summary>
    /// <exception cref="CssTypeError">A length is relative or a percentage.</exception>
    public DomMatrix ToMatrix() => new(AbstractMatrix.CreateExact(Elements(), Is2D));

    /// <summary>m11 through m44 in column-major order, honoring <see cref="Is2D"/>.</summary>
    internal abstract double[] Elements();

    public abstract string Stringify();

    private protected static double Resolve(CssNumericValue value, string unit) => value.To(unit).Value;

    private protected static double Radians(CssNumericValue angle) => Matrix4.Radians(Resolve(angle, "deg"));

    /// <summary>Throws <see cref="CssTypeError"/> when the value does not match.</summary>
    private protected static CssNumericValue Require(CssNumericValue value, Func<CssNumericType, bool> matches, string production)
    {
        ArgumentNullException.ThrowIfNull(value);
        return matches(value.NumericType) ? value : throw new CssTypeError($"The value does not match {production}.");
    }

    private protected static CssNumericValue LengthPercentage(CssNumericValue value) =>
        Require(value, t => t.MatchesWithPercentage(CssNumericBaseType.Length), "<length-percentage>");

    private protected static CssNumericValue LengthOnly(CssNumericValue value) =>
        Require(value, t => t.Matches(CssNumericBaseType.Length), "<length>");

    private protected static CssNumericValue AngleOnly(CssNumericValue value) =>
        Require(value, t => t.Matches(CssNumericBaseType.Angle), "<angle>");

    private protected static CssNumericValue Number(CssNumericValue value) =>
        Require(value, t => t.MatchesNumber(), "<number>");

    private protected static string Args(params CssNumericValue[] values) => string.Join(", ", values.Select(v => v.Stringify()));
}

/// <summary><c>CSSTranslate</c>.</summary>
public sealed class CssTranslate : CssTransformComponent
{
    private CssNumericValue _x;
    private CssNumericValue _y;
    private CssNumericValue _z;

    /// <summary>Throws <see cref="CssTypeError"/> when x or y is not a length-percentage, or z is not a length.</summary>
    public CssTranslate(CssNumericValue x, CssNumericValue y, CssNumericValue? z) : base(z is null)
    {
        _x = LengthPercentage(x);
        _y = LengthPercentage(y);
        _z = z is null ? new CssUnitValue(0, "px") : LengthOnly(z);
    }

    public CssNumericValue X { get => _x; set => _x = LengthPercentage(value); }

    public CssNumericValue Y { get => _y; set => _y = LengthPercentage(value); }

    public CssNumericValue Z { get => _z; set => _z = LengthOnly(value); }

    internal override double[] Elements() => Matrix4.Translation(Resolve(_x, "px"), Resolve(_y, "px"), Is2D ? 0 : Resolve(_z, "px"));

    public override string Stringify() => Is2D ? $"translate({Args(_x, _y)})" : $"translate3d({Args(_x, _y, _z)})";
}

/// <summary><c>CSSRotate</c>.</summary>
public sealed class CssRotate : CssTransformComponent
{
    private CssNumericValue _x;
    private CssNumericValue _y;
    private CssNumericValue _z;
    private CssNumericValue _angle;

    /// <summary>A 2D rotation about the z axis.</summary>
    /// <exception cref="CssTypeError">The angle is not an angle.</exception>
    public CssRotate(CssNumericValue angle) : base(true)
    {
        _angle = AngleOnly(angle);
        _x = new CssUnitValue(0, CssUnits.Number);
        _y = new CssUnitValue(0, CssUnits.Number);
        _z = new CssUnitValue(1, CssUnits.Number);
    }

    /// <summary>A 3D rotation about the vector (x, y, z).</summary>
    /// <exception cref="CssTypeError">The angle is not an angle or an axis coordinate is not a number.</exception>
    public CssRotate(CssNumericValue x, CssNumericValue y, CssNumericValue z, CssNumericValue angle) : base(false)
    {
        _angle = AngleOnly(angle);
        _x = Number(x);
        _y = Number(y);
        _z = Number(z);
    }

    public CssNumericValue X { get => _x; set => _x = Number(value); }

    public CssNumericValue Y { get => _y; set => _y = Number(value); }

    public CssNumericValue Z { get => _z; set => _z = Number(value); }

    public CssNumericValue Angle { get => _angle; set => _angle = AngleOnly(value); }

    internal override double[] Elements() => Is2D
        ? Matrix4.Rotation(0, 0, 1, Radians(_angle))
        : Matrix4.Rotation(Resolve(_x, CssUnits.Number), Resolve(_y, CssUnits.Number), Resolve(_z, CssUnits.Number), Radians(_angle));

    // The spec text omits the space before the angle; that is treated as an editorial error.
    public override string Stringify() => Is2D
        ? $"rotate({_angle.Stringify()})"
        : $"rotate3d({Args(_x, _y, _z)}, {_angle.Stringify()})";
}

/// <summary><c>CSSScale</c>.</summary>
public sealed class CssScale : CssTransformComponent
{
    private CssNumericValue _x;
    private CssNumericValue _y;
    private CssNumericValue _z;

    /// <summary>Throws <see cref="CssTypeError"/> when a factor is not a number.</summary>
    public CssScale(CssNumericValue x, CssNumericValue y, CssNumericValue? z) : base(z is null)
    {
        _x = Number(x);
        _y = Number(y);
        _z = z is null ? new CssUnitValue(1, CssUnits.Number) : Number(z);
    }

    public CssNumericValue X { get => _x; set => _x = Number(value); }

    public CssNumericValue Y { get => _y; set => _y = Number(value); }

    public CssNumericValue Z { get => _z; set => _z = Number(value); }

    internal override double[] Elements() =>
        Matrix4.Scaling(Resolve(_x, CssUnits.Number), Resolve(_y, CssUnits.Number), Is2D ? 1 : Resolve(_z, CssUnits.Number));

    public override string Stringify()
    {
        if (!Is2D)
        {
            return $"scale3d({Args(_x, _y, _z)})";
        }

        return CssNumericValue.EqualNumeric(_x, _y) ? $"scale({_x.Stringify()})" : $"scale({Args(_x, _y)})";
    }
}

/// <summary><c>CSSSkew</c>.</summary>
public sealed class CssSkew : CssTransformComponent
{
    private CssNumericValue _ax;
    private CssNumericValue _ay;

    /// <summary>Throws <see cref="CssTypeError"/> when an angle is not an angle.</summary>
    public CssSkew(CssNumericValue ax, CssNumericValue ay) : base(true)
    {
        _ax = AngleOnly(ax);
        _ay = AngleOnly(ay);
    }

    public CssNumericValue Ax { get => _ax; set => _ax = AngleOnly(value); }

    public CssNumericValue Ay { get => _ay; set => _ay = AngleOnly(value); }

    public override bool Is2D
    {
        get => true;
        set { }
    }

    internal override double[] Elements() =>
        Matrix4.From2D(1, Math.Tan(Radians(_ay)), Math.Tan(Radians(_ax)), 1, 0, 0);

    public override string Stringify() => _ay is CssUnitValue { Value: 0 }
        ? $"skew({_ax.Stringify()})"
        : $"skew({Args(_ax, _ay)})";
}

/// <summary><c>CSSSkewX</c>.</summary>
public sealed class CssSkewX : CssTransformComponent
{
    private CssNumericValue _ax;

    /// <summary>Throws <see cref="CssTypeError"/> when the angle is not an angle.</summary>
    public CssSkewX(CssNumericValue ax) : base(true)
    {
        _ax = AngleOnly(ax);
    }

    public CssNumericValue Ax { get => _ax; set => _ax = AngleOnly(value); }

    public override bool Is2D
    {
        get => true;
        set { }
    }

    internal override double[] Elements() => Matrix4.SkewX(Radians(_ax));

    public override string Stringify() => $"skewX({_ax.Stringify()})";
}

/// <summary><c>CSSSkewY</c>.</summary>
public sealed class CssSkewY : CssTransformComponent
{
    private CssNumericValue _ay;

    /// <summary>Throws <see cref="CssTypeError"/> when the angle is not an angle.</summary>
    public CssSkewY(CssNumericValue ay) : base(true)
    {
        _ay = AngleOnly(ay);
    }

    public CssNumericValue Ay { get => _ay; set => _ay = AngleOnly(value); }

    public override bool Is2D
    {
        get => true;
        set { }
    }

    internal override double[] Elements() => Matrix4.SkewY(Radians(_ay));

    public override string Stringify() => $"skewY({_ay.Stringify()})";
}

/// <summary>The <c>CSSPerspectiveValue</c> union: a length or the keyword <c>none</c>.</summary>
public abstract record CssPerspectiveLength
{
    private CssPerspectiveLength()
    {
    }

    public sealed record Length(CssNumericValue Value) : CssPerspectiveLength;

    public sealed record Keyword(CssKeywordValue Value) : CssPerspectiveLength;
}

/// <summary><c>CSSPerspective</c>.</summary>
public sealed class CssPerspective : CssTransformComponent
{
    private CssPerspectiveLength _length;

    /// <summary>Throws <see cref="CssTypeError"/> when the value is neither a length nor <c>none</c>.</summary>
    public CssPerspective(CssPerspectiveLength length) : base(false)
    {
        _length = Checked(length);
    }

    /// <summary>Throws <see cref="CssTypeError"/> when set to a value that is neither a length nor <c>none</c>.</summary>
    public CssPerspectiveLength Length
    {
        get => _length;
        set => _length = Checked(value);
    }

    public override bool Is2D
    {
        get => false;
        set { }
    }

    private static CssPerspectiveLength Checked(CssPerspectiveLength length) => length switch
    {
        CssPerspectiveLength.Length { Value: var value } => new CssPerspectiveLength.Length(LengthOnly(value)),
        CssPerspectiveLength.Keyword { Value.Value: var keyword } when keyword.Equals("none", StringComparison.OrdinalIgnoreCase) => length,
        _ => throw new CssTypeError("A perspective length must be a <length> or 'none'."),
    };

    internal override double[] Elements() => _length switch
    {
        CssPerspectiveLength.Length { Value: var value } => Matrix4.Perspective(Math.Max(Resolve(value, "px"), 1)),
        _ => Matrix4.Identity(),
    };

    public override string Stringify() => _length switch
    {
        CssPerspectiveLength.Length { Value: CssUnitValue unit } => $"perspective({unit.SerializeWithMinimum(0)})",
        CssPerspectiveLength.Length { Value: var value } => $"perspective({value.Stringify()})",
        CssPerspectiveLength.Keyword { Value: var keyword } => $"perspective({keyword.Stringify()})",
        _ => throw new InvalidOperationException(),
    };
}

/// <summary><c>CSSMatrixComponent</c>.</summary>
public sealed class CssMatrixComponent : CssTransformComponent
{
    /// <summary>A component that copies <paramref name="matrix"/> unless it is already a <see cref="DomMatrix"/>.</summary>
    /// <param name="matrix">The matrix the component holds.</param>
    /// <param name="is2D">The <c>is2D</c> option, or null to take the matrix's flag.</param>
    public CssMatrixComponent(DomMatrixReadOnly matrix, bool? is2D) : base(is2D ?? matrix.Is2D)
    {
        Matrix = matrix as DomMatrix ?? new DomMatrix(AbstractMatrix.CreateExact(matrix.ToFloat64Array(), matrix.Is2D));
    }

    public DomMatrix Matrix { get; set; }

    internal override double[] Elements()
    {
        var m = Matrix.ToFloat64Array();
        return Is2D ? Matrix4.From2D(m[0], m[1], m[4], m[5], m[12], m[13]) : m;
    }

    public override string Stringify() => ToMatrix().Stringify();
}
