// SPDX-License-Identifier: Apache-2.0
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>
/// A convex polygon in a plane's own coordinates. A <see cref="PushPlane"/>
/// with a clip paints only the part of the plane inside it, which is how a
/// plane split by an intersecting plane paints one piece at a time.
/// </summary>
public sealed class PlaneClip
{
    private readonly (double X, double Y)[] _vertices;
    private readonly double _winding;

    /// <summary>A clip from at least three vertices of a convex polygon, in either winding.</summary>
    public PlaneClip(IReadOnlyList<(double X, double Y)> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentOutOfRangeException.ThrowIfLessThan(vertices.Count, 3, nameof(vertices));
        _vertices = [.. vertices];

        double area = 0, minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        for (var i = 0; i < _vertices.Length; i++)
        {
            var (x0, y0) = _vertices[i];
            var (x1, y1) = _vertices[(i + 1) % _vertices.Length];
            area += (x0 * y1) - (x1 * y0);
            minX = Math.Min(minX, x0);
            minY = Math.Min(minY, y0);
            maxX = Math.Max(maxX, x0);
            maxY = Math.Max(maxY, y0);
        }

        _winding = area < 0 ? -1 : 1;
        Bounds = new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    public IReadOnlyList<(double X, double Y)> Vertices => _vertices;

    public Rect Bounds { get; }

    /// <summary>
    /// True when the point lies inside or on the edge. Neighbouring pieces of
    /// a split plane both claim their shared edge, so no seam opens between them.
    /// </summary>
    public bool Contains(double x, double y)
    {
        for (var i = 0; i < _vertices.Length; i++)
        {
            var (x0, y0) = _vertices[i];
            var (x1, y1) = _vertices[(i + 1) % _vertices.Length];
            var cross = ((x1 - x0) * (y - y0)) - ((y1 - y0) * (x - x0));
            if (cross * _winding < -1e-9)
            {
                return false;
            }
        }

        return true;
    }
}
