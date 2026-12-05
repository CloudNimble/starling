// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics.CodeAnalysis;
using Starling.Css.Parser;
using Starling.Css.Values;

namespace Starling.Css.Geometry;

/// <summary>
/// Geometry § 6.2 "parse a string into an abstract matrix". The 2D functions go
/// through <see cref="CssTransformParser.TryParseFunction"/> after a stricter
/// check. That parser serves the <c>transform</c> property, so it resolves
/// relative lengths to 0 and has no 3D functions. Here a length must have an
/// absolute unit, a percentage has no reference box, and the CSS Transforms 2
/// 3D functions build a 4x4 matrix and clear the 2D flag.
/// </summary>
internal static class TransformListParser
{
    public static bool TryParse(string text, [NotNullWhen(true)] out double[]? elements, out bool is2D)
    {
        elements = null;
        is2D = true;
        if (text.Length == 0)
        {
            text = "matrix(1, 0, 0, 1, 0, 0)";
        }

        var value = CssValueParser.Parse(new CssParser(text).ParseComponentValueList());
        if (value is CssKeyword { Name: "none" })
        {
            elements = Matrix4.Identity();
            return true;
        }

        IReadOnlyList<CssValue> functions = value is CssValueList list ? list.Values : [value];
        if (functions.Count == 0)
        {
            return false;
        }

        var matrix = Matrix4.Identity();
        foreach (var item in functions)
        {
            if (item is not CssFunctionValue function)
            {
                return false;
            }

            if (TryParse3D(function, out var function3D))
            {
                is2D = false;
                Matrix4.PostMultiply(matrix, function3D);
            }
            else if (Is3DName(function.Name) || !TryParse2D(function, out var function2D))
            {
                return false;
            }
            else
            {
                Matrix4.PostMultiply(matrix, function2D);
            }
        }

        elements = matrix;
        return true;
    }

    private static bool Is3DName(string name) => name is "matrix3d" or "translate3d" or "translatez" or "scale3d" or "scalez"
        or "rotate3d" or "rotatex" or "rotatey" or "rotatez" or "perspective";

    private static bool TryParse2D(CssFunctionValue function, [NotNullWhen(true)] out double[]? matrix)
    {
        matrix = null;
        // Only the scale functions take a percentage; the shared parser also lets matrix() take one.
        bool scale = function.Name is "scale" or "scalex" or "scaley";
        foreach (var argument in function.Arguments)
        {
            if (argument is CssLength { Unit: var unit } && !unit.IsAbsolute() || !scale && argument is CssPercentage)
            {
                return false;
            }
        }

        if (!CssTransformParser.TryParseFunction(function, out var parsed))
        {
            return false;
        }

        var m = parsed.ToMatrix(0, 0);
        matrix = Matrix4.From2D(m.A, m.B, m.C, m.D, m.E, m.F);
        return true;
    }

    private static bool TryParse3D(CssFunctionValue function, [NotNullWhen(true)] out double[]? matrix)
    {
        matrix = null;
        var args = function.Arguments;
        switch (function.Name)
        {
            case "matrix3d":
                if (args.Count != 16)
                {
                    return false;
                }

                var values = new double[16];
                for (int i = 0; i < 16; i++)
                {
                    if (args[i] is not CssNumber number)
                    {
                        return false;
                    }

                    values[i] = number.Value;
                }

                matrix = values;
                return true;
            case "translate3d":
                if (args.Count == 3 && Length(args[0]) is { } tx && Length(args[1]) is { } ty && Length(args[2]) is { } tz)
                {
                    matrix = Matrix4.Translation(tx, ty, tz);
                }

                break;
            case "translatez":
                if (args is [var z] && Length(z) is { } depth)
                {
                    matrix = Matrix4.Translation(0, 0, depth);
                }

                break;
            case "scale3d":
                if (args.Count == 3 && Scale(args[0]) is { } sx && Scale(args[1]) is { } sy && Scale(args[2]) is { } sz)
                {
                    matrix = Matrix4.Scaling(sx, sy, sz);
                }

                break;
            case "scalez":
                if (args is [var s] && Scale(s) is { } scaleZ)
                {
                    matrix = Matrix4.Scaling(1, 1, scaleZ);
                }

                break;
            case "rotate3d":
                if (args.Count == 4 && args[0] is CssNumber x && args[1] is CssNumber y && args[2] is CssNumber vz && Angle(args[3]) is { } angle)
                {
                    matrix = Matrix4.Rotation(x.Value, y.Value, vz.Value, angle);
                }

                break;
            case "rotatex" or "rotatey" or "rotatez":
                if (args is [var a] && Angle(a) is { } radians)
                {
                    matrix = function.Name switch
                    {
                        "rotatex" => Matrix4.Rotation(1, 0, 0, radians),
                        "rotatey" => Matrix4.Rotation(0, 1, 0, radians),
                        _ => Matrix4.Rotation(0, 0, 1, radians),
                    };
                }

                break;
            case "perspective":
                if (args is [CssKeyword { Name: "none" }])
                {
                    matrix = Matrix4.Identity();
                }
                else if (args is [var d] && Length(d) is { } distance && distance >= 0)
                {
                    // CSS Transforms 2 § 12.2: a depth below 1px is treated as 1px.
                    matrix = Matrix4.Perspective(Math.Max(distance, 1));
                }

                break;
        }

        return matrix is not null;
    }

    private static double? Length(CssValue value) => value switch
    {
        CssLength length when length.Unit.IsAbsolute() => length.Unit.AbsoluteToPx(length.Value),
        CssNumber { Value: 0 } => 0,
        _ => null,
    };

    private static double? Scale(CssValue value) => value switch
    {
        CssNumber number => number.Value,
        CssPercentage percentage => percentage.Value / 100,
        _ => null,
    };

    private static double? Angle(CssValue value) => value switch
    {
        CssAngle angle => angle.InRadians,
        CssNumber { Value: 0 } => 0,
        _ => null,
    };
}
