// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Geometry;

/// <summary>A <c>DOMRectInit</c> dictionary after Web IDL conversion, with its
/// defaults applied.</summary>
public sealed record DomRectInit(double X, double Y, double Width, double Height);

/// <summary>
/// <see href="https://drafts.csswg.org/geometry/#DOMRect">Geometry § 3</see>
/// <c>DOMRectReadOnly</c>. Width and height may be negative, which moves the
/// origin to the right or bottom edge.
/// </summary>
public class DomRectReadOnly
{
    private protected double x;
    private protected double y;
    private protected double width;
    private protected double height;

    /// <summary>The value this object reflects, or null for a plain object.</summary>
    internal GeometryReflection? Reflection { get; set; }

    /// <summary>Sets the rectangle without notifying <see cref="Reflection"/>.</summary>
    internal void Assign(double newX, double newY, double newWidth, double newHeight)
    {
        x = newX;
        y = newY;
        width = newWidth;
        height = newHeight;
    }

    public DomRectReadOnly(double x, double y, double width, double height)
    {
        this.x = x;
        this.y = y;
        this.width = width;
        this.height = height;
    }

    public double X => x;

    public double Y => y;

    public double Width => width;

    public double Height => height;

    // Math.Min and Math.Max return NaN when either value is NaN, which is the
    // spec's NaN-safe minimum and maximum.
    public double Top => Math.Min(y, y + height);

    public double Right => Math.Max(x, x + width);

    public double Bottom => Math.Max(y, y + height);

    public double Left => Math.Min(x, x + width);

    public static DomRectReadOnly FromRect(DomRectInit other) => new(other.X, other.Y, other.Width, other.Height);
}

/// <summary><c>DOMRect</c>: a <see cref="DomRectReadOnly"/> whose position and size script can set.</summary>
public sealed class DomRect : DomRectReadOnly
{
    public DomRect(double x, double y, double width, double height) : base(x, y, width, height)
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

    public new double Width
    {
        get => width;
        set
        {
            Reflection?.CheckWritable();
            width = value;
            Reflection?.Changed();
        }
    }

    public new double Height
    {
        get => height;
        set
        {
            Reflection?.CheckWritable();
            height = value;
            Reflection?.Changed();
        }
    }

    public static new DomRect FromRect(DomRectInit other) => new(other.X, other.Y, other.Width, other.Height);
}

/// <summary><see href="https://drafts.csswg.org/geometry/#DOMRectList">Geometry § 4</see>
/// <c>DOMRectList</c>: a fixed list of rectangles.</summary>
public sealed class DomRectList(IReadOnlyList<DomRect> rects)
{
    /// <summary>The count, held in the 32 bits of an IDL <c>unsigned long</c>.</summary>
    public int Length => rects.Count;

    /// <summary>Null when <paramref name="index"/>, read as unsigned, is not below <see cref="Length"/>.</summary>
    public DomRect? Item(int index) => (uint)index < (uint)rects.Count ? rects[index] : null;
}
