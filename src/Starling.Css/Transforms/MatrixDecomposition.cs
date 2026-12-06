// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Transforms;

/// <summary>
/// Matrix interpolation by decomposition: CSS Transforms 1 "Interpolation of
/// 2D matrices" for two 2D matrices, otherwise CSS Transforms 2
/// "Interpolation of 3D matrices".
/// </summary>
public static class MatrixDecomposition
{
    /// <summary>
    /// Interpolates <paramref name="from"/> towards <paramref name="to"/>.
    /// Returns false when either matrix cannot be decomposed; the caller then
    /// switches discretely.
    /// </summary>
    public static bool TryInterpolate(in TransformMatrix from, in TransformMatrix to, double progress, out TransformMatrix result)
    {
        if (from.Is2D && to.Is2D)
        {
            if (!TryDecompose2D(from, out var a) || !TryDecompose2D(to, out var b))
            {
                result = default;
                return false;
            }

            result = Recompose2D(Interpolate2D(a, b, progress));
            return true;
        }

        if (!TryDecompose3D(from, out var a3) || !TryDecompose3D(to, out var b3))
        {
            result = default;
            return false;
        }

        result = Recompose3D(Interpolate3D(a3, b3, progress));
        return true;
    }

    private readonly record struct Decomposed2D(
        double TranslateX, double TranslateY, double ScaleX, double ScaleY, double AngleDegrees,
        double M11, double M12, double M21, double M22);

    private static bool TryDecompose2D(in TransformMatrix m, out Decomposed2D result)
    {
        double row0x = m.M11, row0y = m.M12, row1x = m.M21, row1y = m.M22;
        var determinant = (row0x * row1y) - (row0y * row1x);
        if (determinant == 0 || !double.IsFinite(determinant))
        {
            result = default;
            return false;
        }

        var scaleX = Math.Sqrt((row0x * row0x) + (row0y * row0y));
        var scaleY = Math.Sqrt((row1x * row1x) + (row1y * row1y));

        // A negative determinant means one axis was flipped: flip the axis
        // with the smaller unit-vector component.
        if (determinant < 0)
        {
            if (row0x < row1y)
            {
                scaleX = -scaleX;
            }
            else
            {
                scaleY = -scaleY;
            }
        }

        if (scaleX != 0)
        {
            row0x /= scaleX;
            row0y /= scaleX;
        }

        if (scaleY != 0)
        {
            row1x /= scaleY;
            row1y /= scaleY;
        }

        var angle = Math.Atan2(row0y, row0x);
        if (angle != 0)
        {
            // Remove the rotation: multiply by rotate(-angle).
            var sn = -row0y;
            var cs = row0x;
            double m11 = row0x, m12 = row0y, m21 = row1x, m22 = row1y;
            row0x = (cs * m11) - (sn * m12);
            row0y = (sn * m11) + (cs * m12);
            row1x = (cs * m21) - (sn * m22);
            row1y = (sn * m21) + (cs * m22);
        }

        result = new Decomposed2D(m.M41, m.M42, scaleX, scaleY, angle * 180 / Math.PI, row0x, row0y, row1x, row1y);
        return double.IsFinite(scaleX) && double.IsFinite(scaleY);
    }

    private static Decomposed2D Interpolate2D(Decomposed2D a, Decomposed2D b, double p)
    {
        // An x flip in one and a y flip in the other become an unflipped rotation.
        if ((a.ScaleX < 0 && b.ScaleY < 0) || (a.ScaleY < 0 && b.ScaleX < 0))
        {
            a = a with { ScaleX = -a.ScaleX, ScaleY = -a.ScaleY, AngleDegrees = a.AngleDegrees + (a.AngleDegrees < 0 ? 180 : -180) };
        }

        var angleA = a.AngleDegrees == 0 ? 360 : a.AngleDegrees;
        var angleB = b.AngleDegrees == 0 ? 360 : b.AngleDegrees;

        // Do not rotate the long way round.
        if (Math.Abs(angleA - angleB) > 180)
        {
            if (angleA > angleB)
            {
                angleA -= 360;
            }
            else
            {
                angleB -= 360;
            }
        }

        return new Decomposed2D(
            Lerp(a.TranslateX, b.TranslateX, p), Lerp(a.TranslateY, b.TranslateY, p),
            Lerp(a.ScaleX, b.ScaleX, p), Lerp(a.ScaleY, b.ScaleY, p),
            Lerp(angleA, angleB, p),
            Lerp(a.M11, b.M11, p), Lerp(a.M12, b.M12, p), Lerp(a.M21, b.M21, p), Lerp(a.M22, b.M22, p));
    }

    // translate × rotate × remaining 2x2 × scale, the inverse of TryDecompose2D.
    // The interpolation can carry a whole turn as 360, so the angle is reduced
    // first to keep an unrotated result exact.
    private static TransformMatrix Recompose2D(Decomposed2D d)
    {
        var remainder = TransformMatrix.FromAffine(d.M11, d.M12, d.M21, d.M22, 0, 0);
        return TransformMatrix.Translate(d.TranslateX, d.TranslateY, 0)
            .Multiply(TransformMatrix.Rotate(d.AngleDegrees % 360 * Math.PI / 180))
            .Multiply(remainder)
            .Multiply(TransformMatrix.Scale(d.ScaleX, d.ScaleY, 1));
    }

    private readonly record struct Vector3(double X, double Y, double Z)
    {
        public double Length => Math.Sqrt(Dot(this));

        public double Dot(Vector3 o) => (X * o.X) + (Y * o.Y) + (Z * o.Z);

        public Vector3 Cross(Vector3 o) => new((Y * o.Z) - (Z * o.Y), (Z * o.X) - (X * o.Z), (X * o.Y) - (Y * o.X));

        public Vector3 Scaled(double s) => new(X * s, Y * s, Z * s);

        public Vector3 Minus(Vector3 o, double s) => new(X - (o.X * s), Y - (o.Y * s), Z - (o.Z * s));
    }

    private readonly record struct Quaternion(double X, double Y, double Z, double W);

    private readonly record struct Decomposed3D(
        Vector3 Translate, Vector3 Scale, Vector3 Skew,
        double PerspectiveX, double PerspectiveY, double PerspectiveZ, double PerspectiveW,
        Quaternion Rotation);

    private static bool TryDecompose3D(in TransformMatrix input, out Decomposed3D result)
    {
        result = default;
        if (input.M44 == 0)
        {
            return false;
        }

        var n = 1 / input.M44;
        Span<double> m = stackalloc double[16];
        input.CopyTo(m);
        for (var i = 0; i < 16; i++)
        {
            m[i] *= n;
        }

        // The perspective-free matrix also tests the upper 3x3 for singularity.
        var perspectiveFree = new TransformMatrix(
            m[0], m[1], m[2], 0, m[4], m[5], m[6], 0, m[8], m[9], m[10], 0, m[12], m[13], m[14], 1);
        if (perspectiveFree.Determinant == 0)
        {
            return false;
        }

        double px = 0, py = 0, pz = 0, pw = 1;
        if (m[3] != 0 || m[7] != 0 || m[11] != 0)
        {
            if (!perspectiveFree.TryInvert(out var inverse))
            {
                return false;
            }

            // Solve perspective = rhs × transpose(inverse(perspectiveFree)).
            double r0 = m[3], r1 = m[7], r2 = m[11], r3 = m[15];
            px = (r0 * inverse.M11) + (r1 * inverse.M12) + (r2 * inverse.M13) + (r3 * inverse.M14);
            py = (r0 * inverse.M21) + (r1 * inverse.M22) + (r2 * inverse.M23) + (r3 * inverse.M24);
            pz = (r0 * inverse.M31) + (r1 * inverse.M32) + (r2 * inverse.M33) + (r3 * inverse.M34);
            pw = (r0 * inverse.M41) + (r1 * inverse.M42) + (r2 * inverse.M43) + (r3 * inverse.M44);
        }

        var translate = new Vector3(m[12], m[13], m[14]);
        var row0 = new Vector3(m[0], m[1], m[2]);
        var row1 = new Vector3(m[4], m[5], m[6]);
        var row2 = new Vector3(m[8], m[9], m[10]);

        var scaleX = row0.Length;
        row0 = row0.Scaled(1 / scaleX);
        var skewXY = row0.Dot(row1);
        row1 = row1.Minus(row0, skewXY);
        var scaleY = row1.Length;
        row1 = row1.Scaled(1 / scaleY);
        skewXY /= scaleY;
        var skewXZ = row0.Dot(row2);
        row2 = row2.Minus(row0, skewXZ);
        var skewYZ = row1.Dot(row2);
        row2 = row2.Minus(row1, skewYZ);
        var scaleZ = row2.Length;
        row2 = row2.Scaled(1 / scaleZ);
        skewXZ /= scaleZ;
        skewYZ /= scaleZ;

        // A left-handed basis negates every scale and axis.
        if (row0.Dot(row1.Cross(row2)) < 0)
        {
            scaleX = -scaleX;
            scaleY = -scaleY;
            scaleZ = -scaleZ;
            row0 = row0.Scaled(-1);
            row1 = row1.Scaled(-1);
            row2 = row2.Scaled(-1);
        }

        var qx = 0.5 * Math.Sqrt(Math.Max(1 + row0.X - row1.Y - row2.Z, 0));
        var qy = 0.5 * Math.Sqrt(Math.Max(1 - row0.X + row1.Y - row2.Z, 0));
        var qz = 0.5 * Math.Sqrt(Math.Max(1 - row0.X - row1.Y + row2.Z, 0));
        var qw = 0.5 * Math.Sqrt(Math.Max(1 + row0.X + row1.Y + row2.Z, 0));
        if (row2.Y > row1.Z)
        {
            qx = -qx;
        }

        if (row0.Z > row2.X)
        {
            qy = -qy;
        }

        if (row1.X > row0.Y)
        {
            qz = -qz;
        }

        result = new Decomposed3D(
            translate, new Vector3(scaleX, scaleY, scaleZ), new Vector3(skewXY, skewXZ, skewYZ),
            px, py, pz, pw, new Quaternion(qx, qy, qz, qw));
        return double.IsFinite(scaleX) && double.IsFinite(scaleY) && double.IsFinite(scaleZ);
    }

    private static Decomposed3D Interpolate3D(Decomposed3D a, Decomposed3D b, double p) => new(
        new Vector3(Lerp(a.Translate.X, b.Translate.X, p), Lerp(a.Translate.Y, b.Translate.Y, p), Lerp(a.Translate.Z, b.Translate.Z, p)),
        new Vector3(Lerp(a.Scale.X, b.Scale.X, p), Lerp(a.Scale.Y, b.Scale.Y, p), Lerp(a.Scale.Z, b.Scale.Z, p)),
        new Vector3(Lerp(a.Skew.X, b.Skew.X, p), Lerp(a.Skew.Y, b.Skew.Y, p), Lerp(a.Skew.Z, b.Skew.Z, p)),
        Lerp(a.PerspectiveX, b.PerspectiveX, p), Lerp(a.PerspectiveY, b.PerspectiveY, p),
        Lerp(a.PerspectiveZ, b.PerspectiveZ, p), Lerp(a.PerspectiveW, b.PerspectiveW, p),
        Slerp(a.Rotation, b.Rotation, p));

    private static Quaternion Slerp(Quaternion a, Quaternion b, double p)
    {
        var product = Math.Clamp((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W), -1, 1);
        if (Math.Abs(product) == 1)
        {
            return a;
        }

        var theta = Math.Acos(product);
        var w = Math.Sin(p * theta) / Math.Sqrt(1 - (product * product));
        var ka = Math.Cos(p * theta) - (product * w);
        return new Quaternion((a.X * ka) + (b.X * w), (a.Y * ka) + (b.Y * w), (a.Z * ka) + (b.Z * w), (a.W * ka) + (b.W * w));
    }

    // perspective × translate × rotate × skew × scale, the inverse of TryDecompose3D.
    private static TransformMatrix Recompose3D(Decomposed3D d)
    {
        var perspective = new TransformMatrix(
            1, 0, 0, d.PerspectiveX, 0, 1, 0, d.PerspectiveY, 0, 0, 1, d.PerspectiveZ, 0, 0, 0, d.PerspectiveW);
        var q = d.Rotation;
        double x = q.X, y = q.Y, z = q.Z, w = q.W;
        var rotation = new TransformMatrix(
            1 - (2 * ((y * y) + (z * z))), 2 * ((x * y) + (z * w)), 2 * ((x * z) - (y * w)), 0,
            2 * ((x * y) - (z * w)), 1 - (2 * ((x * x) + (z * z))), 2 * ((y * z) + (x * w)), 0,
            2 * ((x * z) + (y * w)), 2 * ((y * z) - (x * w)), 1 - (2 * ((x * x) + (y * y))), 0,
            0, 0, 0, 1);
        var skew = new TransformMatrix(
            1, 0, 0, 0, d.Skew.X, 1, 0, 0, d.Skew.Y, d.Skew.Z, 1, 0, 0, 0, 0, 1);
        return perspective
            .Multiply(TransformMatrix.Translate(d.Translate.X, d.Translate.Y, d.Translate.Z))
            .Multiply(rotation)
            .Multiply(skew)
            .Multiply(TransformMatrix.Scale(d.Scale.X, d.Scale.Y, d.Scale.Z));
    }

    private static double Lerp(double a, double b, double p) => a + ((b - a) * p);
}
