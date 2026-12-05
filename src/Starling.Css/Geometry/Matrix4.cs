// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Geometry;

/// <summary>
/// 4x4 matrix arithmetic on 16 elements in the column-major order m11, m12,
/// m13, m14, m21, ..., m44 that the Geometry spec uses. Element mCR is at index
/// <c>(C - 1) * 4 + (R - 1)</c>, so m41 and m42 (the translation) are at 12 and 13.
/// </summary>
internal static class Matrix4
{
    public const int Size = 16;

    public static double[] Identity() => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

    public static double[] From2D(double a, double b, double c, double d, double e, double f) =>
        [a, b, 0, 0, c, d, 0, 0, 0, 0, 1, 0, e, f, 0, 1];

    /// <summary>Replaces <paramref name="left"/> with <c>left · right</c>.</summary>
    public static void PostMultiply(Span<double> left, ReadOnlySpan<double> right)
    {
        Span<double> product = stackalloc double[Size];
        Multiply(left, right, product);
        product.CopyTo(left);
    }

    /// <summary>Replaces <paramref name="right"/> with <c>left · right</c>.</summary>
    public static void PreMultiply(Span<double> right, ReadOnlySpan<double> left)
    {
        Span<double> product = stackalloc double[Size];
        Multiply(left, right, product);
        product.CopyTo(right);
    }

    private static void Multiply(ReadOnlySpan<double> left, ReadOnlySpan<double> right, Span<double> product)
    {
        for (int column = 0; column < 4; column++)
        {
            for (int row = 0; row < 4; row++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    sum += left[k * 4 + row] * right[column * 4 + k];
                }

                product[column * 4 + row] = sum;
            }
        }
    }

    public static double[] Translation(double tx, double ty, double tz)
    {
        var m = Identity();
        m[12] = tx;
        m[13] = ty;
        m[14] = tz;
        return m;
    }

    public static double[] Scaling(double sx, double sy, double sz)
    {
        var m = Identity();
        m[0] = sx;
        m[5] = sy;
        m[10] = sz;
        return m;
    }

    public static double[] SkewX(double radians)
    {
        var m = Identity();
        m[4] = Math.Tan(radians);
        return m;
    }

    public static double[] SkewY(double radians)
    {
        var m = Identity();
        m[1] = Math.Tan(radians);
        return m;
    }

    public static double[] Perspective(double depth)
    {
        var m = Identity();
        m[11] = -1 / depth;
        return m;
    }

    /// <summary>CSS Transforms 2 § 16 rotation about the vector (x, y, z). A vector
    /// that cannot be normalized gives the identity.</summary>
    public static double[] Rotation(double x, double y, double z, double radians)
    {
        double length = Math.Sqrt(x * x + y * y + z * z);
        if (length == 0)
        {
            return Identity();
        }

        x /= length;
        y /= length;
        z /= length;
        double half = radians / 2;
        double sc = Math.Sin(half) * Math.Cos(half);
        double sq = Math.Sin(half) * Math.Sin(half);
        return
        [
            1 - 2 * (y * y + z * z) * sq,
            2 * (x * y * sq + z * sc),
            2 * (x * z * sq - y * sc),
            0,
            2 * (x * y * sq - z * sc),
            1 - 2 * (x * x + z * z) * sq,
            2 * (y * z * sq + x * sc),
            0,
            2 * (x * z * sq + y * sc),
            2 * (y * z * sq - x * sc),
            1 - 2 * (x * x + y * y) * sq,
            0,
            0,
            0,
            0,
            1,
        ];
    }

    public static double Radians(double degrees) => degrees * Math.PI / 180;

    /// <summary>Inverts the 2D part in place. The other elements keep their values.
    /// Returns false, without a change, when the matrix has no inverse.</summary>
    public static bool TryInvert2D(Span<double> m)
    {
        double a = m[0], b = m[1], c = m[4], d = m[5], e = m[12], f = m[13];
        double determinant = a * d - b * c;
        if (determinant == 0 || !double.IsFinite(determinant))
        {
            return false;
        }

        m[0] = d / determinant;
        m[1] = -b / determinant;
        m[4] = -c / determinant;
        m[5] = a / determinant;
        m[12] = (c * f - d * e) / determinant;
        m[13] = (b * e - a * f) / determinant;
        return true;
    }

    /// <summary>Inverts in place by cofactor expansion. Returns false, without a
    /// change, when the matrix has no inverse.</summary>
    public static bool TryInvert(Span<double> m)
    {
        Span<double> inverse = stackalloc double[Size];
        inverse[0] = m[5] * m[10] * m[15] - m[5] * m[11] * m[14] - m[9] * m[6] * m[15] + m[9] * m[7] * m[14] + m[13] * m[6] * m[11] - m[13] * m[7] * m[10];
        inverse[4] = -m[4] * m[10] * m[15] + m[4] * m[11] * m[14] + m[8] * m[6] * m[15] - m[8] * m[7] * m[14] - m[12] * m[6] * m[11] + m[12] * m[7] * m[10];
        inverse[8] = m[4] * m[9] * m[15] - m[4] * m[11] * m[13] - m[8] * m[5] * m[15] + m[8] * m[7] * m[13] + m[12] * m[5] * m[11] - m[12] * m[7] * m[9];
        inverse[12] = -m[4] * m[9] * m[14] + m[4] * m[10] * m[13] + m[8] * m[5] * m[14] - m[8] * m[6] * m[13] - m[12] * m[5] * m[10] + m[12] * m[6] * m[9];
        inverse[1] = -m[1] * m[10] * m[15] + m[1] * m[11] * m[14] + m[9] * m[2] * m[15] - m[9] * m[3] * m[14] - m[13] * m[2] * m[11] + m[13] * m[3] * m[10];
        inverse[5] = m[0] * m[10] * m[15] - m[0] * m[11] * m[14] - m[8] * m[2] * m[15] + m[8] * m[3] * m[14] + m[12] * m[2] * m[11] - m[12] * m[3] * m[10];
        inverse[9] = -m[0] * m[9] * m[15] + m[0] * m[11] * m[13] + m[8] * m[1] * m[15] - m[8] * m[3] * m[13] - m[12] * m[1] * m[11] + m[12] * m[3] * m[9];
        inverse[13] = m[0] * m[9] * m[14] - m[0] * m[10] * m[13] - m[8] * m[1] * m[14] + m[8] * m[2] * m[13] + m[12] * m[1] * m[10] - m[12] * m[2] * m[9];
        inverse[2] = m[1] * m[6] * m[15] - m[1] * m[7] * m[14] - m[5] * m[2] * m[15] + m[5] * m[3] * m[14] + m[13] * m[2] * m[7] - m[13] * m[3] * m[6];
        inverse[6] = -m[0] * m[6] * m[15] + m[0] * m[7] * m[14] + m[4] * m[2] * m[15] - m[4] * m[3] * m[14] - m[12] * m[2] * m[7] + m[12] * m[3] * m[6];
        inverse[10] = m[0] * m[5] * m[15] - m[0] * m[7] * m[13] - m[4] * m[1] * m[15] + m[4] * m[3] * m[13] + m[12] * m[1] * m[7] - m[12] * m[3] * m[5];
        inverse[14] = -m[0] * m[5] * m[14] + m[0] * m[6] * m[13] + m[4] * m[1] * m[14] - m[4] * m[2] * m[13] - m[12] * m[1] * m[6] + m[12] * m[2] * m[5];
        inverse[3] = -m[1] * m[6] * m[11] + m[1] * m[7] * m[10] + m[5] * m[2] * m[11] - m[5] * m[3] * m[10] - m[9] * m[2] * m[7] + m[9] * m[3] * m[6];
        inverse[7] = m[0] * m[6] * m[11] - m[0] * m[7] * m[10] - m[4] * m[2] * m[11] + m[4] * m[3] * m[10] + m[8] * m[2] * m[7] - m[8] * m[3] * m[6];
        inverse[11] = -m[0] * m[5] * m[11] + m[0] * m[7] * m[9] + m[4] * m[1] * m[11] - m[4] * m[3] * m[9] - m[8] * m[1] * m[7] + m[8] * m[3] * m[5];
        inverse[15] = m[0] * m[5] * m[10] - m[0] * m[6] * m[9] - m[4] * m[1] * m[10] + m[4] * m[2] * m[9] + m[8] * m[1] * m[6] - m[8] * m[2] * m[5];

        double determinant = m[0] * inverse[0] + m[1] * inverse[4] + m[2] * inverse[8] + m[3] * inverse[12];
        if (determinant == 0 || !double.IsFinite(determinant))
        {
            return false;
        }

        for (int i = 0; i < Size; i++)
        {
            m[i] = inverse[i] / determinant;
        }

        return true;
    }
}
