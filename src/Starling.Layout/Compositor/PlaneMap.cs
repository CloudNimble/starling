// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Transforms;

namespace Starling.Layout.Compositor;

/// <summary>
/// A projective map of the plane: <c>(x, y) → (X / W, Y / W)</c> with
/// <c>X = M11 x + M21 y + M41</c>, <c>Y = M12 x + M22 y + M42</c> and
/// <c>W = M14 x + M24 y + M44</c>. It is how a flattened element's z = 0
/// plane reaches its parent's plane through a 4x4 transform, so composing
/// plane maps flattens at each step the way paint does.
/// </summary>
public readonly struct PlaneMap
{
    private readonly double _m11, _m21, _m41;
    private readonly double _m12, _m22, _m42;
    private readonly double _m14, _m24, _m44;

    private PlaneMap(double m11, double m21, double m41, double m12, double m22, double m42, double m14, double m24, double m44)
    {
        _m11 = m11;
        _m21 = m21;
        _m41 = m41;
        _m12 = m12;
        _m22 = m22;
        _m42 = m42;
        _m14 = m14;
        _m24 = m24;
        _m44 = m44;
    }

    /// <summary>The map of <paramref name="matrix"/> restricted to its z = 0 plane.</summary>
    public static PlaneMap FromMatrix(in TransformMatrix matrix)
        => new(matrix.M11, matrix.M21, matrix.M41, matrix.M12, matrix.M22, matrix.M42, matrix.M14, matrix.M24, matrix.M44);

    /// <summary>A translation by (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static PlaneMap Translation(double x, double y) => new(1, 0, x, 0, 1, y, 0, 0, 1);

    /// <summary>This map followed by a translation by (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public PlaneMap ThenTranslate(double x, double y)
        => new(_m11 + (x * _m14), _m21 + (x * _m24), _m41 + (x * _m44),
            _m12 + (y * _m14), _m22 + (y * _m24), _m42 + (y * _m44),
            _m14, _m24, _m44);

    /// <summary>This map followed by <paramref name="next"/>.</summary>
    public PlaneMap Then(in PlaneMap next)
        => new(
            (next._m11 * _m11) + (next._m21 * _m12) + (next._m41 * _m14),
            (next._m11 * _m21) + (next._m21 * _m22) + (next._m41 * _m24),
            (next._m11 * _m41) + (next._m21 * _m42) + (next._m41 * _m44),
            (next._m12 * _m11) + (next._m22 * _m12) + (next._m42 * _m14),
            (next._m12 * _m21) + (next._m22 * _m22) + (next._m42 * _m24),
            (next._m12 * _m41) + (next._m22 * _m42) + (next._m42 * _m44),
            (next._m14 * _m11) + (next._m24 * _m12) + (next._m44 * _m14),
            (next._m14 * _m21) + (next._m24 * _m22) + (next._m44 * _m24),
            (next._m14 * _m41) + (next._m24 * _m42) + (next._m44 * _m44));

    /// <summary>The homogeneous image of (<paramref name="x"/>, <paramref name="y"/>).
    /// A point with <c>W ≤ 0</c> lies behind the viewer.</summary>
    public (double X, double Y, double W) Apply(double x, double y)
        => ((_m11 * x) + (_m21 * y) + _m41, (_m12 * x) + (_m22 * y) + _m42, (_m14 * x) + (_m24 * y) + _m44);

    /// <summary>
    /// The point of the source plane that maps to (<paramref name="x"/>,
    /// <paramref name="y"/>). False when the plane is seen edge-on or the
    /// point lies behind the viewer.
    /// </summary>
    public bool TryInvert(double x, double y, out double sourceX, out double sourceY)
    {
        double a = _m11, b = _m21, c = _m41;
        double d = _m12, e = _m22, f = _m42;
        double g = _m14, h = _m24, i = _m44;
        var ia = (e * i) - (f * h);
        var ib = (c * h) - (b * i);
        var ic = (b * f) - (c * e);
        var id = (f * g) - (d * i);
        var ie = (a * i) - (c * g);
        var iF = (c * d) - (a * f);
        var ig = (d * h) - (e * g);
        var ih = (b * g) - (a * h);
        var ii = (a * e) - (b * d);
        var det = (a * ia) + (b * id) + (c * ig);
        sourceX = 0;
        sourceY = 0;
        if (det == 0 || !double.IsFinite(det))
        {
            return false;
        }

        var w = (ig * x) + (ih * y) + ii;
        if (w == 0 || (w / det) <= 0)
        {
            return false;
        }

        sourceX = ((ia * x) + (ib * y) + ic) / w;
        sourceY = ((id * x) + (ie * y) + iF) / w;
        return double.IsFinite(sourceX) && double.IsFinite(sourceY);
    }
}
