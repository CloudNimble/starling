// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;

namespace Starling.Css.FontFace;

/// <summary>
/// The <c>&lt;font-format&gt;</c> and <c>&lt;font-tech&gt;</c> keywords of
/// CSS Fonts 4 §4.3.1, shared by parsing and serialisation.
/// </summary>
internal static class FontSourceKeywords
{
    public static readonly FrozenDictionary<string, FontSourceFormat> Formats =
        new Dictionary<string, FontSourceFormat>(StringComparer.OrdinalIgnoreCase)
        {
            ["collection"] = FontSourceFormat.Collection,
            ["embedded-opentype"] = FontSourceFormat.EmbeddedOpenType,
            ["opentype"] = FontSourceFormat.OpenType,
            ["svg"] = FontSourceFormat.Svg,
            ["truetype"] = FontSourceFormat.TrueType,
            ["woff"] = FontSourceFormat.Woff,
            ["woff2"] = FontSourceFormat.Woff2,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenDictionary<string, FontSourceTechnologies> Technologies =
        new Dictionary<string, FontSourceTechnologies>(StringComparer.OrdinalIgnoreCase)
        {
            ["features-opentype"] = FontSourceTechnologies.FeaturesOpenType,
            ["features-aat"] = FontSourceTechnologies.FeaturesAat,
            ["features-graphite"] = FontSourceTechnologies.FeaturesGraphite,
            ["color-COLRv0"] = FontSourceTechnologies.ColorColrV0,
            ["color-COLRv1"] = FontSourceTechnologies.ColorColrV1,
            ["color-SVG"] = FontSourceTechnologies.ColorSvg,
            ["color-sbix"] = FontSourceTechnologies.ColorSbix,
            ["color-CBDT"] = FontSourceTechnologies.ColorCbdt,
            ["variations"] = FontSourceTechnologies.Variations,
            ["palettes"] = FontSourceTechnologies.Palettes,
            ["incremental"] = FontSourceTechnologies.Incremental,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Serialises a source's <c>format()</c> and <c>tech()</c>; empty when it
    /// has neither.
    /// </summary>
    public static string Serialise(FontSourceFormat format, FontSourceTechnologies technologies)
    {
        var text = string.Empty;
        foreach (var (keyword, value) in Formats)
        {
            if (value == format)
            {
                text = $" format(\"{keyword}\")";
            }
        }

        List<string>? listed = null;
        foreach (var (keyword, value) in Technologies)
        {
            if ((technologies & value) != 0)
            {
                (listed ??= []).Add(keyword);
            }
        }

        if (listed is not null)
        {
            listed.Sort(StringComparer.Ordinal);
            text += $" tech({string.Join(", ", listed)})";
        }

        return text;
    }
}
