// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Geometry;

/// <summary>A <c>DOMQuadInit</c> dictionary after Web IDL conversion. An absent
/// member is <see cref="DomPointInit.Origin"/>.</summary>
public sealed record DomQuadInit(DomPointInit P1, DomPointInit P2, DomPointInit P3, DomPointInit P4);

/// <summary>
/// <see href="https://drafts.csswg.org/geometry/#DOMQuad">Geometry § 5</see>
/// <c>DOMQuad</c>: four points. The points are the same objects for the life of
/// the quad, and script can change their coordinates.
/// </summary>
public sealed class DomQuad
{
    public DomQuad(DomPointInit p1, DomPointInit p2, DomPointInit p3, DomPointInit p4)
        : this(DomPoint.FromPoint(p1), DomPoint.FromPoint(p2), DomPoint.FromPoint(p3), DomPoint.FromPoint(p4))
    {
    }

    private DomQuad(DomPoint p1, DomPoint p2, DomPoint p3, DomPoint p4)
    {
        P1 = p1;
        P2 = p2;
        P3 = p3;
        P4 = p4;
    }

    /// <summary>A quad that holds these point objects, as structured deserialization requires.</summary>
    public static DomQuad FromPoints(DomPoint p1, DomPoint p2, DomPoint p3, DomPoint p4) => new(p1, p2, p3, p4);

    public DomPoint P1 { get; }

    public DomPoint P2 { get; }

    public DomPoint P3 { get; }

    public DomPoint P4 { get; }

    public static DomQuad FromRect(DomRectInit other) => new(
        new DomPointInit(other.X, other.Y, 0, 1),
        new DomPointInit(other.X + other.Width, other.Y, 0, 1),
        new DomPointInit(other.X + other.Width, other.Y + other.Height, 0, 1),
        new DomPointInit(other.X, other.Y + other.Height, 0, 1));

    public static DomQuad FromQuad(DomQuadInit other) => new(other.P1, other.P2, other.P3, other.P4);

    /// <summary>The smallest rectangle that holds the four points. A NaN coordinate
    /// makes the matching edges NaN.</summary>
    public DomRect GetBounds()
    {
        double left = Math.Min(Math.Min(P1.X, P2.X), Math.Min(P3.X, P4.X));
        double top = Math.Min(Math.Min(P1.Y, P2.Y), Math.Min(P3.Y, P4.Y));
        double right = Math.Max(Math.Max(P1.X, P2.X), Math.Max(P3.X, P4.X));
        double bottom = Math.Max(Math.Max(P1.Y, P2.Y), Math.Max(P3.Y, P4.Y));
        return new DomRect(left, top, right - left, bottom - top);
    }
}
