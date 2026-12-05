// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Svg;

/// <summary>The SVG 2 length unit types. Each value is the IDL constant of
/// <c>SVGLength</c>.</summary>
public enum SvgLengthUnit : ushort
{
    Unknown = 0,
    Number = 1,
    Percentage = 2,
    Ems = 3,
    Exs = 4,
    Px = 5,
    Cm = 6,
    Mm = 7,
    In = 8,
    Pt = 9,
    Pc = 10,
}

/// <summary>Which size of the SVG viewport a percentage length resolves
/// against.</summary>
public enum SvgLengthDirection
{
    Unspecified = 0,
    Horizontal,
    Vertical,
}

/// <summary>A number with a known SVG length unit. <see cref="SvgLengthUnit.Unknown"/>
/// never occurs: the parser rejects other units.</summary>
public readonly record struct SvgLengthValue(float Number, SvgLengthUnit Unit)
{
    public static SvgLengthValue Zero { get; } = new(0, SvgLengthUnit.Number);

    public static SvgLengthValue Percent(float number) => new(number, SvgLengthUnit.Percentage);

    /// <summary>SVG 2 §4.5.2 valueAsString: the number, then the canonical unit.</summary>
    public string Serialize() => SvgValueParser.FormatNumber(Number) + Unit switch
    {
        SvgLengthUnit.Percentage => "%",
        SvgLengthUnit.Ems => "em",
        SvgLengthUnit.Exs => "ex",
        SvgLengthUnit.Px => "px",
        SvgLengthUnit.Cm => "cm",
        SvgLengthUnit.Mm => "mm",
        SvgLengthUnit.In => "in",
        SvgLengthUnit.Pt => "pt",
        SvgLengthUnit.Pc => "pc",
        _ => "",
    };

    /// <summary>CSS px per unit for the absolute units, else null.</summary>
    internal static double? AbsoluteScale(SvgLengthUnit unit) => unit switch
    {
        SvgLengthUnit.Number or SvgLengthUnit.Px => 1,
        SvgLengthUnit.Cm => 96 / 2.54,
        SvgLengthUnit.Mm => 96 / 25.4,
        SvgLengthUnit.In => 96,
        SvgLengthUnit.Pt => 96.0 / 72,
        SvgLengthUnit.Pc => 16,
        _ => null,
    };
}

/// <summary>The SVG 2 angle unit types. Each value is the IDL constant of
/// <c>SVGAngle</c>.</summary>
public enum SvgAngleUnit : ushort
{
    Unknown = 0,
    Unspecified = 1,
    Deg = 2,
    Rad = 3,
    Grad = 4,
}

/// <summary>A number with a known SVG angle unit.</summary>
public readonly record struct SvgAngleValue(float Number, SvgAngleUnit Unit)
{
    public static SvgAngleValue Zero { get; } = new(0, SvgAngleUnit.Unspecified);

    public string Serialize() => SvgValueParser.FormatNumber(Number) + Unit switch
    {
        SvgAngleUnit.Deg => "deg",
        SvgAngleUnit.Rad => "rad",
        SvgAngleUnit.Grad => "grad",
        _ => "",
    };

    /// <summary>Degrees per unit.</summary>
    internal static double DegreesPer(SvgAngleUnit unit) => unit switch
    {
        SvgAngleUnit.Rad => 180 / Math.PI,
        SvgAngleUnit.Grad => 0.9,
        _ => 1,
    };
}
