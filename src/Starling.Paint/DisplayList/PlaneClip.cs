// SPDX-License-Identifier: Apache-2.0
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>How a <see cref="PlaneClip"/> edge meets the rest of its plane.</summary>
public enum PlaneEdge
{
    Unknown = 0,

    /// <summary>The plane's own extent or the near clip; the edge clips exactly.</summary>
    Boundary,

    /// <summary>
    /// A split shared with a piece of the same plane that paints later. This
    /// piece covers every pixel the edge touches, so the later piece's
    /// antialiased edge blends over the same layer and no background shows.
    /// </summary>
    SplitPaintedFirst,

    /// <summary>A split shared with a piece of the same plane that paints earlier; the edge antialiases.</summary>
    SplitPaintedLater,
}

/// <summary>A vertex of a <see cref="PlaneClip"/> and the kind of the edge from it to the next vertex.</summary>
public readonly record struct PlaneClipVertex(double X, double Y, PlaneEdge EdgeToNext);

/// <summary>
/// A convex polygon in a plane's own coordinates. A <see cref="PushPlane"/>
/// with a clip paints only the part of the plane inside it, which is how a
/// plane split by an intersecting plane paints one piece at a time.
/// </summary>
public sealed class PlaneClip
{
    private readonly PlaneClipVertex[] _vertices;
    private readonly double _winding;

    /// <summary>A clip from at least three vertices of a convex polygon, in either winding.</summary>
    public PlaneClip(IReadOnlyList<PlaneClipVertex> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentOutOfRangeException.ThrowIfLessThan(vertices.Count, 3, nameof(vertices));
        _vertices = [.. vertices];

        double area = 0, minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        for (var i = 0; i < _vertices.Length; i++)
        {
            var a = _vertices[i];
            var b = _vertices[(i + 1) % _vertices.Length];
            area += (a.X * b.Y) - (b.X * a.Y);
            minX = Math.Min(minX, a.X);
            minY = Math.Min(minY, a.Y);
            maxX = Math.Max(maxX, a.X);
            maxY = Math.Max(maxY, a.Y);
        }

        _winding = area < 0 ? -1 : 1;
        Bounds = new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    public IReadOnlyList<PlaneClipVertex> Vertices => _vertices;

    public Rect Bounds { get; }

    /// <summary>
    /// True when the point lies inside or on every <see cref="PlaneEdge.Boundary"/>
    /// edge. Split edges are left to the caller, which antialiases them in
    /// device space.
    /// </summary>
    public bool ContainsWithinBoundaries(double x, double y)
    {
        for (var i = 0; i < _vertices.Length; i++)
        {
            var a = _vertices[i];
            if (a.EdgeToNext is not PlaneEdge.Boundary)
            {
                continue;
            }

            var b = _vertices[(i + 1) % _vertices.Length];
            var cross = ((b.X - a.X) * (y - a.Y)) - ((b.Y - a.Y) * (x - a.X));
            if (cross * _winding < -1e-9)
            {
                return false;
            }
        }

        return true;
    }
}
