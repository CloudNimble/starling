// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Transforms;

namespace Starling.Css.Geometry;

/// <summary>
/// 4x4 matrix arithmetic on 16 elements in the column-major order m11, m12,
/// m13, m14, m21, ..., m44 that the Geometry spec uses. Element mCR is at index
/// <c>(C - 1) * 4 + (R - 1)</c>, so m41 and m42 (the translation) are at 12 and 13.
/// </summary>
internal static class Matrix4
{
    public const int Size = 16;

    public static double[] Identity() => TransformMatrix.Identity.ToArray();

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
        // Each sum starts from +0, so a product of -0 terms stays +0 as Geometry expects.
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

    public static double[] Translation(double tx, double ty, double tz) => TransformMatrix.Translate(tx, ty, tz).ToArray();

    public static double[] Scaling(double sx, double sy, double sz) => TransformMatrix.Scale(sx, sy, sz).ToArray();

    public static double[] SkewX(double radians) => TransformMatrix.Skew(radians, 0).ToArray();

    public static double[] SkewY(double radians) => TransformMatrix.Skew(0, radians).ToArray();

    /// <summary>CSS Transforms 2 <c>perspective()</c>; a depth below 1px is treated as 1px.</summary>
    public static double[] Perspective(double depth) => TransformMatrix.Perspective(depth).ToArray();

    /// <summary>CSS Transforms 2 rotation about the vector (x, y, z). A vector
    /// that cannot be normalized gives the identity.</summary>
    public static double[] Rotation(double x, double y, double z, double radians) => TransformMatrix.Rotate(x, y, z, radians).ToArray();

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

    /// <summary>Inverts in place. Returns false, without a change, when the
    /// matrix has no inverse.</summary>
    public static bool TryInvert(Span<double> m)
    {
        if (!TransformMatrix.FromColumnMajor(m).TryInvert(out var inverse))
        {
            return false;
        }

        inverse.CopyTo(m);
        return true;
    }
}
