// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;

namespace Starling.Paint.DisplayList;

/// <summary>
/// A <c>&lt;blend-mode&gt;</c> from Compositing and Blending 1 §10, plus
/// <c>plus-lighter</c>, which <c>mix-blend-mode</c> also accepts.
/// </summary>
public enum BlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
    Darken,
    Lighten,
    ColorDodge,
    ColorBurn,
    HardLight,
    SoftLight,
    Difference,
    Exclusion,
    Hue,
    Saturation,
    Color,
    Luminosity,

    /// <summary>The Porter-Duff <c>plus-lighter</c> operator: the sum of the
    /// premultiplied source and backdrop, clamped to 1.</summary>
    PlusLighter,
}

internal static class BlendModes
{
    /// <summary>The mode a computed <c>mix-blend-mode</c> or one
    /// <c>background-blend-mode</c> entry names; <see cref="BlendMode.Normal"/>
    /// for anything else. The CSS parser lowercases keyword names.</summary>
    public static BlendMode FromCss(CssValue? value) => value is CssKeyword { Name: var name } ? FromKeyword(name) : BlendMode.Normal;

    /// <summary>The mode a lowercase <c>&lt;blend-mode&gt;</c> keyword names;
    /// <see cref="BlendMode.Normal"/> for anything else.</summary>
    public static BlendMode FromKeyword(string name) => name switch
    {
        "multiply" => BlendMode.Multiply,
        "screen" => BlendMode.Screen,
        "overlay" => BlendMode.Overlay,
        "darken" => BlendMode.Darken,
        "lighten" => BlendMode.Lighten,
        "color-dodge" => BlendMode.ColorDodge,
        "color-burn" => BlendMode.ColorBurn,
        "hard-light" => BlendMode.HardLight,
        "soft-light" => BlendMode.SoftLight,
        "difference" => BlendMode.Difference,
        "exclusion" => BlendMode.Exclusion,
        "hue" => BlendMode.Hue,
        "saturation" => BlendMode.Saturation,
        "color" => BlendMode.Color,
        "luminosity" => BlendMode.Luminosity,
        "plus-lighter" => BlendMode.PlusLighter,
        _ => BlendMode.Normal,
    };
}
