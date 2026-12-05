// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Canvas;

/// <summary>
/// A 2D affine transform in the canvas convention: a point (x, y) maps to
/// (A·x + C·y + E, B·x + D·y + F).
/// </summary>
public readonly record struct CanvasMatrix(double A, double B, double C, double D, double E, double F)
{
    public static CanvasMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    public bool IsFinite =>
        double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C)
        && double.IsFinite(D) && double.IsFinite(E) && double.IsFinite(F);

    public double Determinant => A * D - B * C;

    public bool IsInvertible => IsFinite && Determinant is var det && det != 0 && double.IsFinite(det);

    /// <summary>This matrix followed by nothing else, with <paramref name="right"/>
    /// applied to points first: the canvas "multiply on the right".</summary>
    public CanvasMatrix Multiply(CanvasMatrix right) => new(
        A * right.A + C * right.B,
        B * right.A + D * right.B,
        A * right.C + C * right.D,
        B * right.C + D * right.D,
        A * right.E + C * right.F + E,
        B * right.E + D * right.F + F);

    /// <summary>The inverse, or null when the matrix is singular or not finite.</summary>
    public CanvasMatrix? Invert()
    {
        if (!IsInvertible)
        {
            return null;
        }

        var det = Determinant;
        return new CanvasMatrix(
            D / det,
            -B / det,
            -C / det,
            A / det,
            (C * F - D * E) / det,
            (B * E - A * F) / det);
    }

    public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
}
