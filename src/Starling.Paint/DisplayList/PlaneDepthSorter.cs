// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Transforms;
using Starling.Layout;

namespace Starling.Paint.DisplayList;

/// <summary>A plane of a 3D rendering context: its map into the context's parent space and its extent.</summary>
internal readonly record struct DepthPlane(TransformMatrix Matrix, Rect Bounds);

/// <summary>A piece of plane <see cref="Plane"/> to paint; a null clip paints the whole plane.</summary>
internal readonly record struct PlaneFragment(int Plane, PlaneClip? Clip);

/// <summary>
/// CSS Transforms 2 §6: orders the planes of a 3D rendering context back to
/// front. A binary space partition splits planes that intersect, so each
/// piece lies wholly in front of or behind every other. The partition works
/// after the perspective divide, where the viewer looks along -z from
/// infinitely far and a larger z is nearer. Coplanar planes keep their
/// paint order.
/// </summary>
internal static class PlaneDepthSorter
{
    // Points this close to a plane, in px after the divide, lie on it.
    private const double OnPlane = 0.01;

    // The near clip: a point with a smaller homogeneous weight lies at or behind the viewer.
    private const double MinWeight = 1e-4;

    public static List<PlaneFragment> Sort(IReadOnlyList<DepthPlane> planes)
    {
        var polygons = new List<Polygon>(planes.Count);
        for (var i = 0; i < planes.Count; i++)
        {
            var plane = planes[i];
            var b = plane.Bounds;
            List<(double X, double Y)> quad = [(b.X, b.Y), (b.Right, b.Y), (b.Right, b.Bottom), (b.X, b.Bottom)];
            var visible = ClipInFront(quad, plane.Matrix);
            if (visible.Count >= 3)
            {
                polygons.Add(new Polygon(i, visible, Whole: ReferenceEquals(visible, quad)));
            }
        }

        var fragments = new List<PlaneFragment>(polygons.Count);
        Partition(polygons, planes, fragments);
        return fragments;
    }

    private static void Partition(List<Polygon> polygons, IReadOnlyList<DepthPlane> planes, List<PlaneFragment> output)
    {
        if (polygons.Count == 0)
        {
            return;
        }

        if (polygons.Count == 1)
        {
            output.Add(Fragment(polygons[0]));
            return;
        }

        var splitter = polygons[0];
        if (!TryPlaneOf(splitter, planes[splitter.Plane].Matrix, out var plane))
        {
            // A plane collapsed to a line or point paints nothing.
            Partition(polygons.GetRange(1, polygons.Count - 1), planes, output);
            return;
        }

        var coplanar = new List<Polygon> { splitter };
        var front = new List<Polygon>();
        var back = new List<Polygon>();
        for (var i = 1; i < polygons.Count; i++)
        {
            Split(polygons[i], planes[polygons[i].Plane].Matrix, plane, coplanar, front, back);
        }

        // The viewer is on the front side when the normal points toward +z.
        var (near, far) = plane.NormalZ >= 0 ? (front, back) : (back, front);
        Partition(far, planes, output);
        foreach (var polygon in coplanar)
        {
            output.Add(Fragment(polygon));
        }

        Partition(near, planes, output);
    }

    private static PlaneFragment Fragment(Polygon polygon)
        => new(polygon.Plane, polygon.Whole ? null : new PlaneClip(polygon.Vertices));

    /// <summary>The part of <paramref name="polygon"/> in front of the viewer.</summary>
    private static List<(double X, double Y)> ClipInFront(List<(double X, double Y)> polygon, in TransformMatrix m)
    {
        var allInFront = true;
        foreach (var (x, y) in polygon)
        {
            allInFront &= Weight(m, x, y) > MinWeight;
        }

        if (allInFront)
        {
            return polygon;
        }

        var result = new List<(double X, double Y)>(polygon.Count + 1);
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var ga = Weight(m, a.X, a.Y) - MinWeight;
            var gb = Weight(m, b.X, b.Y) - MinWeight;
            if (ga > 0)
            {
                result.Add(a);
            }

            if ((ga > 0) != (gb > 0))
            {
                result.Add(Lerp(a, b, ga / (ga - gb)));
            }
        }

        return result;
    }

    /// <summary>
    /// Sorts <paramref name="polygon"/> to one side of <paramref name="plane"/>,
    /// splitting it where it crosses. The signed distance is affine in the
    /// polygon's own coordinates before the divide, so the crossing point
    /// along an edge interpolates exactly there.
    /// </summary>
    private static void Split(Polygon polygon, in TransformMatrix m, SplitPlane plane, List<Polygon> coplanar, List<Polygon> front, List<Polygon> back)
    {
        var vertices = polygon.Vertices;
        var count = vertices.Count;
        Span<double> g = count <= 16 ? stackalloc double[count] : new double[count];
        Span<int> side = count <= 16 ? stackalloc int[count] : new int[count];
        bool anyFront = false, anyBack = false;
        for (var i = 0; i < count; i++)
        {
            var (x, y) = vertices[i];
            g[i] = plane.Evaluate(m, x, y);
            var distance = g[i] / Weight(m, x, y);
            side[i] = distance > OnPlane ? 1 : distance < -OnPlane ? -1 : 0;
            anyFront |= side[i] > 0;
            anyBack |= side[i] < 0;
        }

        if (!anyFront && !anyBack)
        {
            coplanar.Add(polygon);
            return;
        }

        if (!anyBack)
        {
            front.Add(polygon);
            return;
        }

        if (!anyFront)
        {
            back.Add(polygon);
            return;
        }

        var frontPart = new List<(double X, double Y)>(count + 1);
        var backPart = new List<(double X, double Y)>(count + 1);
        for (var i = 0; i < count; i++)
        {
            var j = (i + 1) % count;
            if (side[i] >= 0)
            {
                frontPart.Add(vertices[i]);
            }

            if (side[i] <= 0)
            {
                backPart.Add(vertices[i]);
            }

            if (side[i] * side[j] < 0)
            {
                var crossing = Lerp(vertices[i], vertices[j], g[i] / (g[i] - g[j]));
                frontPart.Add(crossing);
                backPart.Add(crossing);
            }
        }

        if (frontPart.Count >= 3)
        {
            front.Add(new Polygon(polygon.Plane, frontPart, Whole: false));
        }

        if (backPart.Count >= 3)
        {
            back.Add(new Polygon(polygon.Plane, backPart, Whole: false));
        }
    }

    /// <summary>The polygon's plane after the divide, from Newell's normal of its projected vertices.</summary>
    private static bool TryPlaneOf(Polygon polygon, in TransformMatrix m, out SplitPlane plane)
    {
        double nx = 0, ny = 0, nz = 0, cx = 0, cy = 0, cz = 0;
        var vertices = polygon.Vertices;
        var (px, py, pz) = Project(m, vertices[^1].X, vertices[^1].Y);
        foreach (var (x, y) in vertices)
        {
            var (qx, qy, qz) = Project(m, x, y);
            nx += (py - qy) * (pz + qz);
            ny += (pz - qz) * (px + qx);
            nz += (px - qx) * (py + qy);
            cx += qx;
            cy += qy;
            cz += qz;
            (px, py, pz) = (qx, qy, qz);
        }

        var length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
        if (length < 1e-9 || !double.IsFinite(length))
        {
            plane = default;
            return false;
        }

        nx /= length;
        ny /= length;
        nz /= length;
        var n = vertices.Count;
        plane = new SplitPlane(nx, ny, nz, -((nx * cx) + (ny * cy) + (nz * cz)) / n);
        return true;
    }

    private static (double X, double Y, double Z) Project(in TransformMatrix m, double x, double y)
    {
        var w = Weight(m, x, y);
        return (
            ((m.M11 * x) + (m.M21 * y) + m.M41) / w,
            ((m.M12 * x) + (m.M22 * y) + m.M42) / w,
            ((m.M13 * x) + (m.M23 * y) + m.M43) / w);
    }

    private static double Weight(in TransformMatrix m, double x, double y)
        => (m.M14 * x) + (m.M24 * y) + m.M44;

    private static (double X, double Y) Lerp((double X, double Y) a, (double X, double Y) b, double t)
        => (a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    /// <summary>A convex piece of a plane in that plane's own coordinates, all in front of the viewer.</summary>
    private sealed record Polygon(int Plane, List<(double X, double Y)> Vertices, bool Whole);

    /// <summary>n · p + d = 0 after the divide, with n of unit length.</summary>
    private readonly record struct SplitPlane(double NormalX, double NormalY, double NormalZ, double D)
    {
        /// <summary>The signed distance times the point's weight: affine in the plane's coordinates.</summary>
        public double Evaluate(in TransformMatrix m, double x, double y)
            => (NormalX * ((m.M11 * x) + (m.M21 * y) + m.M41))
                + (NormalY * ((m.M12 * x) + (m.M22 * y) + m.M42))
                + (NormalZ * ((m.M13 * x) + (m.M23 * y) + m.M43))
                + (D * Weight(m, x, y));
    }
}
