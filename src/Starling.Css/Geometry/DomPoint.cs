// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Geometry;

/// <summary>A <c>DOMPointInit</c> dictionary after Web IDL conversion, with its
/// defaults applied.</summary>
public sealed record DomPointInit(double X, double Y, double Z, double W)
{
    public static DomPointInit Origin { get; } = new(0, 0, 0, 1);
}

/// <summary>
/// <see href="https://drafts.csswg.org/geometry/#DOMPoint">Geometry § 2</see>
/// <c>DOMPointReadOnly</c>: a point with a perspective value.
/// </summary>
public class DomPointReadOnly
{
    private protected double x;
    private protected double y;
    private protected double z;
    private protected double w;

    /// <summary>The value this object reflects, or null for a plain object.</summary>
    internal GeometryReflection? Reflection { get; set; }

    /// <summary>Sets the 2D coordinates without notifying <see cref="Reflection"/>.</summary>
    internal void Assign(double newX, double newY)
    {
        x = newX;
        y = newY;
    }

    public DomPointReadOnly(double x, double y, double z, double w)
    {
        this.x = x;
        this.y = y;
        this.z = z;
        this.w = w;
    }

    public double X => x;

    public double Y => y;

    public double Z => z;

    public double W => w;

    public static DomPointReadOnly FromPoint(DomPointInit other) => new(other.X, other.Y, other.Z, other.W);

    /// <summary>Returns a new point. This point does not change.</summary>
    public DomPoint MatrixTransform(AbstractMatrix matrix) => matrix.Transform(this);
}

/// <summary><c>DOMPoint</c>: a <see cref="DomPointReadOnly"/> whose coordinates script can set.</summary>
public sealed class DomPoint : DomPointReadOnly
{
    public DomPoint(double x, double y, double z, double w) : base(x, y, z, w)
    {
    }

    public new double X
    {
        get => x;
        set
        {
            Reflection?.CheckWritable();
            x = value;
            Reflection?.Changed();
        }
    }

    public new double Y
    {
        get => y;
        set
        {
            Reflection?.CheckWritable();
            y = value;
            Reflection?.Changed();
        }
    }

    public new double Z
    {
        get => z;
        set
        {
            Reflection?.CheckWritable();
            z = value;
            Reflection?.Changed();
        }
    }

    public new double W
    {
        get => w;
        set
        {
            Reflection?.CheckWritable();
            w = value;
            Reflection?.Changed();
        }
    }

    public static new DomPoint FromPoint(DomPointInit other) => new(other.X, other.Y, other.Z, other.W);
}
