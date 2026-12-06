// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Transforms;
using Starling.Layout;
using Starling.Layout.Compositor;

namespace Starling.Paint.DisplayList;

/// <summary>
/// A plane of a 3D rendering context: its map into the context's parent
/// space, its extent, and the half-planes of its own coordinates that the
/// overflow clips of the boxes it takes part through leave visible.
/// </summary>
internal readonly record struct DepthPlane(TransformMatrix Matrix, Rect Bounds, IReadOnlyList<PlaneHalfSpace> Clips);

/// <summary>A piece of plane <see cref="Plane"/> to paint; a null clip paints the whole plane.</summary>
internal readonly record struct PlaneFragment(int Plane, PlaneClip? Clip);

/// <summary>
/// CSS Transforms 2 §6: orders the planes of a 3D rendering context back to
/// front. A binary space partition splits planes that intersect, so each
/// piece lies wholly in front of or behind every other. The partition works
/// after the perspective divide, where the viewer looks along -z from
/// infinitely far and a larger z is nearer. Coplanar planes keep their
/// paint order. Each split edge records which of its two pieces paints
/// first, so the backend can antialias it without a seam.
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
            List<PlaneClipVertex> quad =
            [
                new(b.X, b.Y, PlaneEdge.Boundary),
                new(b.Right, b.Y, PlaneEdge.Boundary),
                new(b.Right, b.Bottom, PlaneEdge.Boundary),
                new(b.X, b.Bottom, PlaneEdge.Boundary),
            ];
            var visible = ClipInFront(quad, plane.Matrix);
            foreach (var clip in plane.Clips)
            {
                visible = ClipTo(visible, clip);
            }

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

        // The viewer is on the front side when the normal points toward +z,
        // and the far side paints first.
        var frontPaintsFirst = plane.NormalZ < 0;
        var coplanar = new List<Polygon> { splitter };
        var front = new List<Polygon>();
        var back = new List<Polygon>();
        for (var i = 1; i < polygons.Count; i++)
        {
            Split(polygons[i], planes[polygons[i].Plane].Matrix, plane, frontPaintsFirst, coplanar, front, back);
        }

        var (near, far) = frontPaintsFirst ? (back, front) : (front, back);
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
    private static List<PlaneClipVertex> ClipInFront(List<PlaneClipVertex> polygon, in TransformMatrix m)
    {
        var allInFront = true;
        foreach (var vertex in polygon)
        {
            allInFront &= Weight(m, vertex.X, vertex.Y) > MinWeight;
        }

        if (allInFront)
        {
            return polygon;
        }

        var result = new List<PlaneClipVertex>(polygon.Count + 1);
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
                // Leaving the visible side, the new edge runs along the near clip.
                result.Add(Lerp(a, b, ga / (ga - gb), ga > 0 ? PlaneEdge.Boundary : a.EdgeToNext));
            }
        }

        return result;
    }

    /// <summary>The part of <paramref name="polygon"/> inside <paramref name="clip"/>; the polygon itself when wholly inside.</summary>
    private static List<PlaneClipVertex> ClipTo(List<PlaneClipVertex> polygon, PlaneHalfSpace clip)
    {
        var allInside = true;
        foreach (var vertex in polygon)
        {
            allInside &= clip.Evaluate(vertex.X, vertex.Y) >= 0;
        }

        if (allInside)
        {
            return polygon;
        }

        var result = new List<PlaneClipVertex>(polygon.Count + 1);
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var ga = clip.Evaluate(a.X, a.Y);
            var gb = clip.Evaluate(b.X, b.Y);
            if (ga >= 0)
            {
                result.Add(a);
            }

            if ((ga >= 0) != (gb >= 0))
            {
                // Leaving the inside, the new edge runs along the clip.
                result.Add(Lerp(a, b, ga / (ga - gb), ga >= 0 ? PlaneEdge.Boundary : a.EdgeToNext));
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
    private static void Split(Polygon polygon, in TransformMatrix m, SplitPlane plane, bool frontPaintsFirst,
        List<Polygon> coplanar, List<Polygon> front, List<Polygon> back)
    {
        var vertices = polygon.Vertices;
        var count = vertices.Count;
        Span<double> g = count <= 16 ? stackalloc double[count] : new double[count];
        Span<int> side = count <= 16 ? stackalloc int[count] : new int[count];
        bool anyFront = false, anyBack = false;
        for (var i = 0; i < count; i++)
        {
            var (x, y, _) = vertices[i];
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

        var frontSplit = frontPaintsFirst ? PlaneEdge.SplitPaintedFirst : PlaneEdge.SplitPaintedLater;
        var backSplit = frontPaintsFirst ? PlaneEdge.SplitPaintedLater : PlaneEdge.SplitPaintedFirst;
        var frontPart = new List<PlaneClipVertex>(count + 1);
        var backPart = new List<PlaneClipVertex>(count + 1);
        for (var i = 0; i < count; i++)
        {
            var j = (i + 1) % count;
            var vertex = vertices[i];

            // A kept vertex on the plane whose edge crosses to the other side
            // starts the new edge that runs along the plane.
            if (side[i] >= 0)
            {
                frontPart.Add(side[i] == 0 && side[j] < 0 ? vertex with { EdgeToNext = frontSplit } : vertex);
            }

            if (side[i] <= 0)
            {
                backPart.Add(side[i] == 0 && side[j] > 0 ? vertex with { EdgeToNext = backSplit } : vertex);
            }

            if (side[i] * side[j] < 0)
            {
                // Entering a side, the edge continues along the original
                // edge; leaving it, the edge runs along the plane.
                var t = g[i] / (g[i] - g[j]);
                var entersFront = side[j] > 0;
                frontPart.Add(Lerp(vertex, vertices[j], t, entersFront ? vertex.EdgeToNext : frontSplit));
                backPart.Add(Lerp(vertex, vertices[j], t, entersFront ? backSplit : vertex.EdgeToNext));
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
        foreach (var (x, y, _) in vertices)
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

    private static PlaneClipVertex Lerp(PlaneClipVertex a, PlaneClipVertex b, double t, PlaneEdge edgeToNext)
        => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), edgeToNext);

    /// <summary>A convex piece of a plane in that plane's own coordinates, all in front of the viewer.</summary>
    private sealed record Polygon(int Plane, List<PlaneClipVertex> Vertices, bool Whole);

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
