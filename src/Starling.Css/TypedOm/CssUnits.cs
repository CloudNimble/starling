// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Starling.Css.TypedOm;

/// <summary>A unit that Typed OM accepts. <see cref="Canonical"/> names the
/// canonical unit of its compatible set; <see cref="Ratio"/> converts one of this
/// unit to the canonical unit. A unit with no compatible set is its own canonical
/// unit.</summary>
internal sealed record CssUnit(string Name, CssNumericBaseType? BaseType, string Canonical, double Ratio);

/// <summary>
/// The units of CSS Typed OM 1 § 4.4 "create a type" and the compatible sets of
/// CSS Values 4 § 6.1. "number" and "percent" are the unitless and percentage
/// pseudo-units.
/// </summary>
internal static class CssUnits
{
    public const string Number = "number";
    public const string Percent = "percent";

    // The CSS namespace factory names, in IDL order. Each is also the unit's
    // canonical spelling: Q, Hz and kHz keep their capitals.
    public static IReadOnlyList<string> FactoryNames { get; } =
    [
        "number", "percent",
        "cap", "ch", "em", "ex", "ic", "lh", "rcap", "rch", "rem", "rex", "ric", "rlh",
        "vw", "vh", "vi", "vb", "vmin", "vmax", "svw", "svh", "svi", "svb", "svmin", "svmax",
        "lvw", "lvh", "lvi", "lvb", "lvmin", "lvmax", "dvw", "dvh", "dvi", "dvb", "dvmin", "dvmax",
        "cqw", "cqh", "cqi", "cqb", "cqmin", "cqmax",
        "cm", "mm", "Q", "in", "pt", "pc", "px",
        "deg", "grad", "rad", "turn",
        "s", "ms",
        "Hz", "kHz",
        "dpi", "dpcm", "dppx",
        "fr",
    ];

    private static readonly FrozenDictionary<string, CssUnit> ByName = Build();

    private static FrozenDictionary<string, CssUnit> Build()
    {
        var units = new List<CssUnit>
        {
            new(Number, null, Number, 1),
            new(Percent, CssNumericBaseType.Percent, Percent, 1),
            new("px", CssNumericBaseType.Length, "px", 1),
            new("cm", CssNumericBaseType.Length, "px", 96 / 2.54),
            new("mm", CssNumericBaseType.Length, "px", 96 / 25.4),
            new("Q", CssNumericBaseType.Length, "px", 96 / 101.6),
            new("in", CssNumericBaseType.Length, "px", 96),
            new("pt", CssNumericBaseType.Length, "px", 96.0 / 72),
            new("pc", CssNumericBaseType.Length, "px", 16),
            new("deg", CssNumericBaseType.Angle, "deg", 1),
            new("grad", CssNumericBaseType.Angle, "deg", 0.9),
            new("rad", CssNumericBaseType.Angle, "deg", 180 / Math.PI),
            new("turn", CssNumericBaseType.Angle, "deg", 360),
            new("s", CssNumericBaseType.Time, "s", 1),
            new("ms", CssNumericBaseType.Time, "s", 0.001),
            new("Hz", CssNumericBaseType.Frequency, "Hz", 1),
            new("kHz", CssNumericBaseType.Frequency, "Hz", 1000),
            new("dppx", CssNumericBaseType.Resolution, "dppx", 1),
            new("x", CssNumericBaseType.Resolution, "dppx", 1),
            new("dpi", CssNumericBaseType.Resolution, "dppx", 1 / 96.0),
            new("dpcm", CssNumericBaseType.Resolution, "dppx", 2.54 / 96),
            new("fr", CssNumericBaseType.Flex, "fr", 1),
        };

        // Font-relative, viewport and container lengths have no compatible units.
        foreach (string name in FactoryNames)
        {
            if (!units.Any(u => u.Name == name))
            {
                units.Add(new(name, CssNumericBaseType.Length, name, 1));
            }
        }

        return units.ToFrozenDictionary(u => u.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>CSS units are ASCII case-insensitive; the result has the canonical spelling.</summary>
    public static bool TryGet(string name, [NotNullWhen(true)] out CssUnit? unit) => ByName.TryGetValue(name, out unit);

    public static bool AreCompatible(CssUnit a, CssUnit b) => a.Canonical == b.Canonical;
}
