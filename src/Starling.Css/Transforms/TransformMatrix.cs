// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;
using Starling.Css.Values;

namespace Starling.Css.Transforms;

/// <summary>
/// A 4x4 transformation matrix in the column-major order of CSS Transforms 2
/// and Geometry 1: <c>M{C}{R}</c> is the element in column C and row R, so
/// <c>M41</c>, <c>M42</c> and <c>M43</c> hold the translation. Points are
/// column vectors and <c>a.Multiply(b)</c> applies <c>b</c> first.
/// </summary>
public readonly struct TransformMatrix : IEquatable<TransformMatrix>
{
    public readonly double M11, M12, M13, M14;
    public readonly double M21, M22, M23, M24;
    public readonly double M31, M32, M33, M34;
    public readonly double M41, M42, M43, M44;

    public TransformMatrix(
        double m11, double m12, double m13, double m14,
        double m21, double m22, double m23, double m24,
        double m31, double m32, double m33, double m34,
        double m41, double m42, double m43, double m44)
    {
        M11 = m11; M12 = m12; M13 = m13; M14 = m14;
        M21 = m21; M22 = m22; M23 = m23; M24 = m24;
        M31 = m31; M32 = m32; M33 = m33; M34 = m34;
        M41 = m41; M42 = m42; M43 = m43; M44 = m44;
    }

    public static TransformMatrix Identity { get; } = new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

    /// <summary>The 3D form of the 2D matrix <c>matrix(a, b, c, d, e, f)</c>.</summary>
    public static TransformMatrix FromAffine(double a, double b, double c, double d, double e, double f)
        => new(a, b, 0, 0, c, d, 0, 0, 0, 0, 1, 0, e, f, 0, 1);

    public static TransformMatrix FromAffine(Matrix2D m) => FromAffine(m.A, m.B, m.C, m.D, m.E, m.F);

    /// <summary>Reads 16 elements in column-major order.</summary>
    public static TransformMatrix FromColumnMajor(ReadOnlySpan<double> m)
        => new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);

    public static TransformMatrix Translate(double x, double y, double z)
        => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1);

    public static TransformMatrix Scale(double x, double y, double z)
        => new(x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, 1);

    /// <summary>A 2D rotation by <paramref name="radians"/>, clockwise on screen.</summary>
    public static TransformMatrix Rotate(double radians)
    {
        var (sin, cos) = Math.SinCos(radians);
        return FromAffine(cos, sin, -sin, cos, 0, 0);
    }

    /// <summary>
    /// CSS Transforms 2 rotation by <paramref name="radians"/> about the vector
    /// (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>). A vector
    /// that cannot be normalised gives the identity.
    /// </summary>
    public static TransformMatrix Rotate(double x, double y, double z, double radians)
    {
        var length = Math.Sqrt((x * x) + (y * y) + (z * z));
        if (length == 0 || !double.IsFinite(length))
        {
            return Identity;
        }

        x /= length;
        y /= length;
        z /= length;
        var (s, c) = Math.SinCos(radians / 2);
        var sc = s * c;
        var sq = s * s;
        return new(
            1 - (2 * ((y * y) + (z * z)) * sq), 2 * ((x * y * sq) + (z * sc)), 2 * ((x * z * sq) - (y * sc)), 0,
            2 * ((x * y * sq) - (z * sc)), 1 - (2 * ((x * x) + (z * z)) * sq), 2 * ((y * z * sq) + (x * sc)), 0,
            2 * ((x * z * sq) + (y * sc)), 2 * ((y * z * sq) - (x * sc)), 1 - (2 * ((x * x) + (y * y)) * sq), 0,
            0, 0, 0, 1);
    }

    public static TransformMatrix Skew(double xRadians, double yRadians)
        => FromAffine(1, Math.Tan(yRadians), Math.Tan(xRadians), 1, 0, 0);

    /// <summary>CSS Transforms 2 <c>perspective()</c>. A depth below 1px is treated as 1px.</summary>
    public static TransformMatrix Perspective(double depth)
        => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, -1 / Math.Max(depth, 1), 0, 0, 0, 1);

    /// <summary>Returns <c>this × other</c>: <paramref name="other"/> applies first.</summary>
    public TransformMatrix Multiply(in TransformMatrix other)
    {
        // Each result column is this matrix applied to the matching column of other.
        return new(
            (M11 * other.M11) + (M21 * other.M12) + (M31 * other.M13) + (M41 * other.M14),
            (M12 * other.M11) + (M22 * other.M12) + (M32 * other.M13) + (M42 * other.M14),
            (M13 * other.M11) + (M23 * other.M12) + (M33 * other.M13) + (M43 * other.M14),
            (M14 * other.M11) + (M24 * other.M12) + (M34 * other.M13) + (M44 * other.M14),
            (M11 * other.M21) + (M21 * other.M22) + (M31 * other.M23) + (M41 * other.M24),
            (M12 * other.M21) + (M22 * other.M22) + (M32 * other.M23) + (M42 * other.M24),
            (M13 * other.M21) + (M23 * other.M22) + (M33 * other.M23) + (M43 * other.M24),
            (M14 * other.M21) + (M24 * other.M22) + (M34 * other.M23) + (M44 * other.M24),
            (M11 * other.M31) + (M21 * other.M32) + (M31 * other.M33) + (M41 * other.M34),
            (M12 * other.M31) + (M22 * other.M32) + (M32 * other.M33) + (M42 * other.M34),
            (M13 * other.M31) + (M23 * other.M32) + (M33 * other.M33) + (M43 * other.M34),
            (M14 * other.M31) + (M24 * other.M32) + (M34 * other.M33) + (M44 * other.M34),
            (M11 * other.M41) + (M21 * other.M42) + (M31 * other.M43) + (M41 * other.M44),
            (M12 * other.M41) + (M22 * other.M42) + (M32 * other.M43) + (M42 * other.M44),
            (M13 * other.M41) + (M23 * other.M42) + (M33 * other.M43) + (M43 * other.M44),
            (M14 * other.M41) + (M24 * other.M42) + (M34 * other.M43) + (M44 * other.M44));
    }

    /// <summary>Returns <c>T(x, y, 0) × this × T(-x, -y, 0)</c>: this matrix applied about (x, y).</summary>
    public TransformMatrix About(double x, double y)
        => x == 0 && y == 0 ? this : Translate(x, y, 0).Multiply(this).Multiply(Translate(-x, -y, 0));

    public bool IsIdentity => Equals(Identity);

    /// <summary>
    /// CSS Transforms 2: the matrix is 2D when only m11, m12, m21, m22, m41 and
    /// m42 differ from the identity.
    /// </summary>
    public bool Is2D
        => M13 == 0 && M14 == 0 && M23 == 0 && M24 == 0
           && M31 == 0 && M32 == 0 && M33 == 1 && M34 == 0
           && M43 == 0 && M44 == 1;

    /// <summary>
    /// True when the map from the z = 0 plane to the screen is affine, so the
    /// flattened element can paint with a 2D matrix and no perspective divide.
    /// </summary>
    public bool IsAffineOnPlane => M14 == 0 && M24 == 0 && M44 != 0 && double.IsFinite(M44);

    /// <summary>The map from the z = 0 plane to the screen as an affine matrix.
    /// Only meaningful when <see cref="IsAffineOnPlane"/>.</summary>
    public Matrix2D ToAffineOnPlane()
        => new(M11 / M44, M12 / M44, M21 / M44, M22 / M44, M41 / M44, M42 / M44);

    /// <summary>Maps the point (x, y, 0) to the screen. <c>W</c> is the
    /// homogeneous weight before the divide; a point with <c>W ≤ 0</c> lies
    /// behind the viewer.</summary>
    public (double X, double Y, double W) ProjectPoint(double x, double y)
    {
        var w = (M14 * x) + (M24 * y) + M44;
        var px = (M11 * x) + (M21 * y) + M41;
        var py = (M12 * x) + (M22 * y) + M42;
        return (px / w, py / w, w);
    }

    /// <summary>
    /// Maps a screen point back to the z = 0 plane of the transformed element.
    /// Returns false when the plane is seen edge-on or the point lies behind the viewer.
    /// </summary>
    public bool TryUnprojectPoint(double x, double y, out double localX, out double localY)
    {
        // The plane map is the 3x3 homography of columns 1, 2 and 4 over rows 1, 2 and 4.
        double a = M11, b = M21, c = M41;
        double d = M12, e = M22, f = M42;
        double g = M14, h = M24, i = M44;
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
        localX = 0;
        localY = 0;
        if (det == 0 || !double.IsFinite(det))
        {
            return false;
        }

        var w = (ig * x) + (ih * y) + ii;
        if (w == 0 || (w / det) <= 0)
        {
            return false;
        }

        localX = ((ia * x) + (ib * y) + ic) / w;
        localY = ((id * x) + (ie * y) + iF) / w;
        return double.IsFinite(localX) && double.IsFinite(localY);
    }

    /// <summary>
    /// CSS Transforms 2 backface visibility: the back face shows when the m33
    /// element of the inverse matrix is negative. A matrix with no inverse shows
    /// its front face.
    /// </summary>
    public bool IsBackFaceShowing
    {
        get
        {
            // m33 of the inverse is the (3,3) cofactor over the determinant; that
            // cofactor is the determinant of the plane homography.
            var cofactor = (M11 * ((M22 * M44) - (M42 * M24)))
                - (M21 * ((M12 * M44) - (M42 * M14)))
                + (M41 * ((M12 * M24) - (M22 * M14)));
            var det = Determinant;
            return det != 0 && double.IsFinite(det) && cofactor / det < 0;
        }
    }

    public double Determinant
    {
        get
        {
            var s0 = (M11 * M22) - (M21 * M12);
            var s1 = (M11 * M23) - (M21 * M13);
            var s2 = (M11 * M24) - (M21 * M14);
            var s3 = (M12 * M23) - (M22 * M13);
            var s4 = (M12 * M24) - (M22 * M14);
            var s5 = (M13 * M24) - (M23 * M14);
            var c5 = (M33 * M44) - (M43 * M34);
            var c4 = (M32 * M44) - (M42 * M34);
            var c3 = (M32 * M43) - (M42 * M33);
            var c2 = (M31 * M44) - (M41 * M34);
            var c1 = (M31 * M43) - (M41 * M33);
            var c0 = (M31 * M42) - (M41 * M32);
            return (s0 * c5) - (s1 * c4) + (s2 * c3) + (s3 * c2) - (s4 * c1) + (s5 * c0);
        }
    }

    /// <summary>Inverts by cofactor expansion. Returns false when the matrix has no inverse.</summary>
    public bool TryInvert(out TransformMatrix inverse)
    {
        Span<double> m = stackalloc double[16];
        CopyTo(m);
        Span<double> inv = stackalloc double[16];
        inv[0] = (m[5] * m[10] * m[15]) - (m[5] * m[11] * m[14]) - (m[9] * m[6] * m[15]) + (m[9] * m[7] * m[14]) + (m[13] * m[6] * m[11]) - (m[13] * m[7] * m[10]);
        inv[4] = (-m[4] * m[10] * m[15]) + (m[4] * m[11] * m[14]) + (m[8] * m[6] * m[15]) - (m[8] * m[7] * m[14]) - (m[12] * m[6] * m[11]) + (m[12] * m[7] * m[10]);
        inv[8] = (m[4] * m[9] * m[15]) - (m[4] * m[11] * m[13]) - (m[8] * m[5] * m[15]) + (m[8] * m[7] * m[13]) + (m[12] * m[5] * m[11]) - (m[12] * m[7] * m[9]);
        inv[12] = (-m[4] * m[9] * m[14]) + (m[4] * m[10] * m[13]) + (m[8] * m[5] * m[14]) - (m[8] * m[6] * m[13]) - (m[12] * m[5] * m[10]) + (m[12] * m[6] * m[9]);
        inv[1] = (-m[1] * m[10] * m[15]) + (m[1] * m[11] * m[14]) + (m[9] * m[2] * m[15]) - (m[9] * m[3] * m[14]) - (m[13] * m[2] * m[11]) + (m[13] * m[3] * m[10]);
        inv[5] = (m[0] * m[10] * m[15]) - (m[0] * m[11] * m[14]) - (m[8] * m[2] * m[15]) + (m[8] * m[3] * m[14]) + (m[12] * m[2] * m[11]) - (m[12] * m[3] * m[10]);
        inv[9] = (-m[0] * m[9] * m[15]) + (m[0] * m[11] * m[13]) + (m[8] * m[1] * m[15]) - (m[8] * m[3] * m[13]) - (m[12] * m[1] * m[11]) + (m[12] * m[3] * m[9]);
        inv[13] = (m[0] * m[9] * m[14]) - (m[0] * m[10] * m[13]) - (m[8] * m[1] * m[14]) + (m[8] * m[2] * m[13]) + (m[12] * m[1] * m[10]) - (m[12] * m[2] * m[9]);
        inv[2] = (m[1] * m[6] * m[15]) - (m[1] * m[7] * m[14]) - (m[5] * m[2] * m[15]) + (m[5] * m[3] * m[14]) + (m[13] * m[2] * m[7]) - (m[13] * m[3] * m[6]);
        inv[6] = (-m[0] * m[6] * m[15]) + (m[0] * m[7] * m[14]) + (m[4] * m[2] * m[15]) - (m[4] * m[3] * m[14]) - (m[12] * m[2] * m[7]) + (m[12] * m[3] * m[6]);
        inv[10] = (m[0] * m[5] * m[15]) - (m[0] * m[7] * m[13]) - (m[4] * m[1] * m[15]) + (m[4] * m[3] * m[13]) + (m[12] * m[1] * m[7]) - (m[12] * m[3] * m[5]);
        inv[14] = (-m[0] * m[5] * m[14]) + (m[0] * m[6] * m[13]) + (m[4] * m[1] * m[14]) - (m[4] * m[2] * m[13]) - (m[12] * m[1] * m[6]) + (m[12] * m[2] * m[5]);
        inv[3] = (-m[1] * m[6] * m[11]) + (m[1] * m[7] * m[10]) + (m[5] * m[2] * m[11]) - (m[5] * m[3] * m[10]) - (m[9] * m[2] * m[7]) + (m[9] * m[3] * m[6]);
        inv[7] = (m[0] * m[6] * m[11]) - (m[0] * m[7] * m[10]) - (m[4] * m[2] * m[11]) + (m[4] * m[3] * m[10]) + (m[8] * m[2] * m[7]) - (m[8] * m[3] * m[6]);
        inv[11] = (-m[0] * m[5] * m[11]) + (m[0] * m[7] * m[9]) + (m[4] * m[1] * m[11]) - (m[4] * m[3] * m[9]) - (m[8] * m[1] * m[7]) + (m[8] * m[3] * m[5]);
        inv[15] = (m[0] * m[5] * m[10]) - (m[0] * m[6] * m[9]) - (m[4] * m[1] * m[10]) + (m[4] * m[2] * m[9]) + (m[8] * m[1] * m[6]) - (m[8] * m[2] * m[5]);

        var det = (m[0] * inv[0]) + (m[1] * inv[4]) + (m[2] * inv[8]) + (m[3] * inv[12]);
        if (det == 0 || !double.IsFinite(det))
        {
            inverse = Identity;
            return false;
        }

        for (var i = 0; i < 16; i++)
        {
            inv[i] /= det;
        }

        inverse = FromColumnMajor(inv);
        return true;
    }

    /// <summary>Writes the 16 elements in column-major order.</summary>
    public void CopyTo(Span<double> destination)
    {
        destination[0] = M11; destination[1] = M12; destination[2] = M13; destination[3] = M14;
        destination[4] = M21; destination[5] = M22; destination[6] = M23; destination[7] = M24;
        destination[8] = M31; destination[9] = M32; destination[10] = M33; destination[11] = M34;
        destination[12] = M41; destination[13] = M42; destination[14] = M43; destination[15] = M44;
    }

    public double[] ToArray()
    {
        var array = new double[16];
        CopyTo(array);
        return array;
    }

    /// <summary>
    /// The computed-value serialisation of CSS Transforms 1 and 2:
    /// <c>matrix()</c> for a 2D matrix, otherwise <c>matrix3d()</c>. Numbers
    /// keep six significant digits, as Chrome and Firefox print them.
    /// </summary>
    public string ToCssString()
    {
        var text = new StringBuilder(Is2D ? "matrix(" : "matrix3d(");
        if (Is2D)
        {
            AppendList(text, [M11, M12, M21, M22, M41, M42]);
        }
        else
        {
            Span<double> all = stackalloc double[16];
            CopyTo(all);
            AppendList(text, all);
        }

        return text.Append(')').ToString();
    }

    private static void AppendList(StringBuilder text, ReadOnlySpan<double> values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            if (i > 0)
            {
                text.Append(", ");
            }

            text.Append(FormatNumber(values[i]));
        }
    }

    /// <summary>A number in six significant digits, without a negative zero.</summary>
    internal static string FormatNumber(double value)
    {
        if (value == 0 || !double.IsFinite(value))
        {
            return value == 0 ? "0" : value.ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e", StringComparison.Ordinal);
    }

    public bool Equals(TransformMatrix other)
        => M11 == other.M11 && M12 == other.M12 && M13 == other.M13 && M14 == other.M14
           && M21 == other.M21 && M22 == other.M22 && M23 == other.M23 && M24 == other.M24
           && M31 == other.M31 && M32 == other.M32 && M33 == other.M33 && M34 == other.M34
           && M41 == other.M41 && M42 == other.M42 && M43 == other.M43 && M44 == other.M44;

    public override bool Equals(object? obj) => obj is TransformMatrix other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            HashCode.Combine(M11, M12, M13, M14, M21, M22, M23, M24),
            HashCode.Combine(M31, M32, M33, M34, M41, M42, M43, M44));

    public static bool operator ==(TransformMatrix left, TransformMatrix right) => left.Equals(right);

    public static bool operator !=(TransformMatrix left, TransformMatrix right) => !left.Equals(right);

    public override string ToString() => ToCssString();
}
