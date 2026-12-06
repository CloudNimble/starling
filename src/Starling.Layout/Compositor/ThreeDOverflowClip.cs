// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Transforms;

namespace Starling.Layout.Compositor;

/// <summary>A half-plane a·x + b·y + c ≥ 0 in a plane's own coordinates.</summary>
public readonly record struct PlaneHalfSpace(double A, double B, double C)
{
    public double Evaluate(double x, double y) => (A * x) + (B * y) + C;
}

/// <summary>
/// The overflow clip of a box that preserves 3D, in that box's own
/// coordinates, for the planes that take part through it. The clip is the
/// clip edge extruded along the box's z axis: a point of a descendant plane
/// is inside when its x and y in the box's coordinates fall inside the edge,
/// whatever its depth. An axis whose overflow is not clipped is unbounded.
/// </summary>
public sealed class ThreeDOverflowClip
{
    private readonly TransformMatrix _inverse;

    private ThreeDOverflowClip(TransformMatrix inverse, double left, double top, double right, double bottom)
    {
        _inverse = inverse;
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }

    public double Left { get; }

    public double Top { get; }

    public double Right { get; }

    public double Bottom { get; }

    /// <summary>
    /// The clip of <paramref name="box"/>, whose border box is at
    /// (<paramref name="frameX"/>, <paramref name="frameY"/>) and whose
    /// coordinates map into the context by <paramref name="matrix"/>; null
    /// when neither axis has <c>overflow: clip</c> or the map is singular.
    /// </summary>
    public static ThreeDOverflowClip? Of(Box.Box box, ComputedStyle style, double frameX, double frameY, in TransformMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(style);
        return OverflowClipEdge.Of(box, style, frameX, frameY) is { } edge && matrix.TryInvert(out var inverse)
            ? new ThreeDOverflowClip(inverse, edge.Left, edge.Top, edge.Right, edge.Bottom)
            : null;
    }

    /// <summary>
    /// Adds to <paramref name="output"/> the half-planes, in the coordinates
    /// of a plane mapped into the context by <paramref name="planeMatrix"/>,
    /// that hold its points inside this clip. The box's x and y are
    /// projective in the plane's coordinates, so each edge is a line there.
    /// </summary>
    public void AddHalfSpaces(in TransformMatrix planeMatrix, List<PlaneHalfSpace> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var r = _inverse.Multiply(planeMatrix);
        if (double.IsFinite(Left))
        {
            output.Add(new PlaneHalfSpace(r.M11 - (Left * r.M14), r.M21 - (Left * r.M24), r.M41 - (Left * r.M44)));
            output.Add(new PlaneHalfSpace((Right * r.M14) - r.M11, (Right * r.M24) - r.M21, (Right * r.M44) - r.M41));
        }

        if (double.IsFinite(Top))
        {
            output.Add(new PlaneHalfSpace(r.M12 - (Top * r.M14), r.M22 - (Top * r.M24), r.M42 - (Top * r.M44)));
            output.Add(new PlaneHalfSpace((Bottom * r.M14) - r.M12, (Bottom * r.M24) - r.M22, (Bottom * r.M44) - r.M42));
        }
    }

    /// <summary>True when the point (<paramref name="x"/>, <paramref name="y"/>) of the plane mapped by <paramref name="planeMatrix"/> lies inside.</summary>
    public bool Contains(in TransformMatrix planeMatrix, double x, double y)
    {
        var r = _inverse.Multiply(planeMatrix);
        var w = (r.M14 * x) + (r.M24 * y) + r.M44;
        if (w <= 0)
        {
            return false;
        }

        var bx = ((r.M11 * x) + (r.M21 * y) + r.M41) / w;
        var by = ((r.M12 * x) + (r.M22 * y) + r.M42) / w;
        return bx >= Left && bx <= Right && by >= Top && by <= Bottom;
    }
}
