// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics.CodeAnalysis;
using Starling.Css.Parser;
using Starling.Css.Transforms;
using Starling.Css.Values;

namespace Starling.Css.Geometry;

/// <summary>
/// A valid matrix input: the 16 elements of a
/// <see href="https://drafts.csswg.org/geometry/#DOMMatrix">Geometry § 6</see>
/// 4x4 abstract matrix and its "is 2D" flag. Only a checked source creates
/// one: a 6- or 16-element sequence, a CSS transform list, or a
/// <see cref="DomMatrixInit"/> after "validate and fixup".
/// </summary>
public sealed class AbstractMatrix
{
    private readonly double[] _elements;

    private AbstractMatrix(double[] elements, bool is2D)
    {
        _elements = elements;
        Is2D = is2D;
    }

    public bool Is2D { get; }

    /// <summary>m11 through m44 in column-major order.</summary>
    public ReadOnlySpan<double> Elements => _elements;

    public static AbstractMatrix Identity { get; } = new(Matrix4.Identity(), true);

    /// <summary>Geometry § 6.3 "create a 2d matrix" for 6 values and "create a 3d
    /// matrix" for 16. Any other length has no matrix.</summary>
    public static bool TryFromSequence(ReadOnlySpan<double> values, [NotNullWhen(true)] out AbstractMatrix? matrix)
    {
        matrix = values.Length switch
        {
            6 => new AbstractMatrix(Matrix4.From2D(values[0], values[1], values[2], values[3], values[4], values[5]), true),
            16 => new AbstractMatrix(values.ToArray(), false),
            _ => null,
        };
        return matrix is not null;
    }

    /// <summary>Geometry § 6.2 "parse a string into an abstract matrix". Fails for
    /// text that is not a CSS <c>transform</c> value, for relative lengths and
    /// percentages, and for keywords other than <c>none</c>.</summary>
    public static bool TryParse(string transformList, [NotNullWhen(true)] out AbstractMatrix? matrix)
    {
        matrix = null;
        if (transformList.Length == 0)
        {
            transformList = "matrix(1, 0, 0, 1, 0, 0)";
        }

        var value = CssValueParser.Parse(new CssParser(transformList).ParseComponentValueList());
        if (TransformParser.IsNone(value))
        {
            matrix = new AbstractMatrix(Matrix4.Identity(), true);
            return true;
        }

        if (!TransformParser.TryParseList(value, out var list) || list.NeedsContext)
        {
            return false;
        }

        matrix = new AbstractMatrix(list.ToMatrix(TransformContext.Empty).ToArray(), list.Is2D);
        return true;
    }

    // A copy of a matrix object keeps every element, such as a -0 m13 in a 2D matrix.
    internal static AbstractMatrix CreateExact(double[] elements, bool is2D) => new(elements, is2D);

    internal static AbstractMatrix Create(double[] elements, bool is2D) => is2D
        ? new AbstractMatrix(Matrix4.From2D(elements[0], elements[1], elements[4], elements[5], elements[12], elements[13]), true)
        : new AbstractMatrix(elements, false);

    /// <summary>Geometry § 2.1 "transform a point with a matrix": the point as a
    /// column vector, pre-multiplied by this matrix.</summary>
    public DomPoint Transform(DomPointReadOnly point)
    {
        var m = _elements;
        double x = point.X, y = point.Y, z = point.Z, w = point.W;
        return new DomPoint(
            m[0] * x + m[4] * y + m[8] * z + m[12] * w,
            m[1] * x + m[5] * y + m[9] * z + m[13] * w,
            m[2] * x + m[6] * y + m[10] * z + m[14] * w,
            m[3] * x + m[7] * y + m[11] * z + m[15] * w);
    }
}

/// <summary>
/// A <c>DOMMatrixInit</c> dictionary after Web IDL conversion, before
/// "validate and fixup". A null member was absent.
/// </summary>
public sealed record DomMatrixInit
{
    public double? A { get; init; }
    public double? B { get; init; }
    public double? C { get; init; }
    public double? D { get; init; }
    public double? E { get; init; }
    public double? F { get; init; }
    public double? M11 { get; init; }
    public double? M12 { get; init; }
    public double? M21 { get; init; }
    public double? M22 { get; init; }
    public double? M41 { get; init; }
    public double? M42 { get; init; }
    public required double M13 { get; init; }
    public required double M14 { get; init; }
    public required double M23 { get; init; }
    public required double M24 { get; init; }
    public required double M31 { get; init; }
    public required double M32 { get; init; }
    public required double M33 { get; init; }
    public required double M34 { get; init; }
    public required double M43 { get; init; }
    public required double M44 { get; init; }
    public bool? Is2D { get; init; }

    /// <summary>Geometry § 6.1 "validate and fixup". <paramref name="error"/> names
    /// the failed check, which Web IDL reports as a <c>TypeError</c>.</summary>
    public bool TryValidateAndFixup([NotNullWhen(true)] out AbstractMatrix? matrix, [NotNullWhen(false)] out string? error)
    {
        matrix = null;
        if ((Conflict(A, M11, "a", "m11") ?? Conflict(B, M12, "b", "m12") ?? Conflict(C, M21, "c", "m21")
            ?? Conflict(D, M22, "d", "m22") ?? Conflict(E, M41, "e", "m41") ?? Conflict(F, M42, "f", "m42")) is { } conflict)
        {
            error = conflict;
            return false;
        }

        bool has3D = M13 != 0 || M14 != 0 || M23 != 0 || M24 != 0 || M31 != 0 || M32 != 0 || M34 != 0 || M43 != 0 || M33 != 1 || M44 != 1;
        if (Is2D == true && has3D)
        {
            error = "is2D is true, but the 3D members are not the identity.";
            return false;
        }

        double[] elements =
        [
            M11 ?? A ?? 1, M12 ?? B ?? 0, M13, M14,
            M21 ?? C ?? 0, M22 ?? D ?? 1, M23, M24,
            M31, M32, M33, M34,
            M41 ?? E ?? 0, M42 ?? F ?? 0, M43, M44,
        ];
        matrix = AbstractMatrix.Create(elements, Is2D ?? !has3D);
        error = null;
        return true;
    }

    private static string? Conflict(double? alias, double? element, string aliasName, string elementName) =>
        alias is { } a && element is { } m && !SameValueZero(a, m) ? $"{aliasName} and {elementName} differ." : null;

    private static bool SameValueZero(double a, double b) => a == b || (double.IsNaN(a) && double.IsNaN(b));
}
