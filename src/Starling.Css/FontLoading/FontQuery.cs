// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Css.Tokenizer;

namespace Starling.Css.FontLoading;

/// <summary>
/// A <c>font</c> shorthand value parsed for "find the matching font faces"
/// (CSS Font Loading 3 §4): the family list and the requested style, with
/// relative values absolutized against the initial values.
/// </summary>
internal sealed record FontQuery(IReadOnlyList<string> Families, FontSlopeRequest Slope, double Weight, double WidthPercent)
{
    private static readonly FrozenSet<string> s_systemFonts = new[]
    {
        "caption", "icon", "menu", "message-box", "small-caption", "status-bar",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> s_widthKeywords = new[]
    {
        "ultra-condensed", "extra-condensed", "condensed", "semi-condensed",
        "semi-expanded", "expanded", "extra-expanded", "ultra-expanded",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> s_sizeKeywords = new[]
    {
        "xx-small", "x-small", "small", "medium", "large", "x-large", "xx-large", "xxx-large",
        "smaller", "larger", "math",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> s_lengthUnits = new[]
    {
        "px", "cm", "mm", "q", "in", "pt", "pc", "em", "rem", "ex", "rex", "cap", "rcap", "ch", "rch",
        "ic", "ric", "lh", "rlh", "vw", "vh", "vi", "vb", "vmin", "vmax", "svw", "svh", "svi", "svb",
        "svmin", "svmax", "lvw", "lvh", "lvi", "lvb", "lvmin", "lvmax", "dvw", "dvh", "dvi", "dvb",
        "dvmin", "dvmax", "cqw", "cqh", "cqi", "cqb", "cqmin", "cqmax",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Parses <paramref name="font"/> with the CSS Fonts 4 §2.8 grammar of the
    /// <c>font</c> shorthand. Returns null for a syntax error or a CSS-wide
    /// keyword. A system font keyword names no family.
    /// </summary>
    public static FontQuery? Parse(string font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (FontValueReader.Create(font) is not { } reader)
        {
            return null;
        }

        if (reader.PeekToken() is { Type: CssTokenType.Ident } first)
        {
            if (FontFaceDescriptorParser.IsCssWideOrDefault(first.Value) && !first.Value.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                reader.Next();
                return null;
            }

            if (s_systemFonts.Contains(first.Value))
            {
                reader.Next();
                return reader.AtEnd ? new FontQuery([], new FontSlopeRequest.Normal(), 400, 100) : null;
            }
        }

        // [ <'font-style'> || <font-variant-css2> || <'font-weight'> || <font-width-css3> ]?
        FontSlopeRequest? slope = null;
        double? weight = null;
        double? width = null;
        var variant = false;
        var normals = 0;
        while (reader.PeekToken() is { } token && !IsFontSize(token, reader.Peek()))
        {
            if (token.Type == CssTokenType.Ident)
            {
                var name = token.Value.ToLowerInvariant();
                if (name == "normal" && normals + Count(slope, weight, width, variant) < 4)
                {
                    normals++;
                }
                else if (name == "italic" && slope is null)
                {
                    slope = new FontSlopeRequest.Italic();
                }
                else if (name == "oblique" && slope is null)
                {
                    reader.Next();
                    var angle = 14d;
                    if (reader.PeekToken() is { } next && TryAngle(next, out var degrees))
                    {
                        if (degrees is < -90 or > 90)
                        {
                            return null;
                        }

                        angle = degrees;
                        reader.Next();
                    }

                    slope = new FontSlopeRequest.Oblique(angle);
                    continue;
                }
                else if (name == "small-caps" && !variant)
                {
                    variant = true;
                }
                else if (name is "bold" or "bolder" && weight is null)
                {
                    // bolder and lighter are relative to the initial normal (400).
                    weight = 700;
                }
                else if (name == "lighter" && weight is null)
                {
                    weight = 100;
                }
                else if (s_widthKeywords.Contains(name) && width is null)
                {
                    width = FontFaceDescriptorParser.WidthPercent(name);
                }
                else
                {
                    return null;
                }
            }
            else if (token.Type == CssTokenType.Number && token.Number is >= 1 and <= 1000 && weight is null)
            {
                weight = token.Number;
            }
            else
            {
                return null;
            }

            reader.Next();
        }

        // <'font-size'> [ / <'line-height'> ]?
        if (reader.PeekToken() is not { } size || !IsFontSize(size, reader.Peek()))
        {
            return null;
        }

        reader.Next();
        if (reader.PeekToken() is { Type: CssTokenType.Delim, Delimiter: '/' })
        {
            reader.Next();
            if (!IsLineHeight(reader))
            {
                return null;
            }
        }

        // <'font-family'> = [ <family-name> | <generic-family> ]#
        var families = new List<string>();
        do
        {
            if (FontFaceDescriptorParser.ReadFamilyName(reader, allowGeneric: true) is not { } family)
            {
                return null;
            }

            families.Add(family.Name);
        }
        while (reader.TryComma());

        if (!reader.AtEnd)
        {
            return null;
        }

        return new FontQuery(families, slope ?? new FontSlopeRequest.Normal(), weight ?? 400, width ?? 100);

        static int Count(FontSlopeRequest? slope, double? weight, double? width, bool variant) =>
            (slope is null ? 0 : 1) + (weight is null ? 0 : 1) + (width is null ? 0 : 1) + (variant ? 1 : 0);
    }

    private static bool IsFontSize(CssToken token, Parser.CssComponentValue? value)
    {
        if (value is Parser.CssFunction function)
        {
            return function.Name.ToLowerInvariant() is "calc" or "min" or "max" or "clamp";
        }

        return token.Type switch
        {
            CssTokenType.Ident => s_sizeKeywords.Contains(token.Value),
            CssTokenType.Dimension => token.Number >= 0 && s_lengthUnits.Contains(token.Unit),
            CssTokenType.Percentage => token.Number >= 0,
            CssTokenType.Number => token.Number == 0,
            _ => false,
        };
    }

    private static bool IsLineHeight(FontValueReader reader)
    {
        var value = reader.Peek();
        if (value is Parser.CssFunction function)
        {
            reader.Next();
            return function.Name.ToLowerInvariant() is "calc" or "min" or "max" or "clamp";
        }

        if (reader.PeekToken() is not { } token)
        {
            return false;
        }

        var valid = token.Type switch
        {
            CssTokenType.Ident => token.Value.Equals("normal", StringComparison.OrdinalIgnoreCase),
            CssTokenType.Number or CssTokenType.Percentage => token.Number >= 0,
            CssTokenType.Dimension => token.Number >= 0 && s_lengthUnits.Contains(token.Unit),
            _ => false,
        };
        if (valid)
        {
            reader.Next();
        }

        return valid;
    }

    private static bool TryAngle(CssToken token, out double degrees)
    {
        degrees = 0;
        if (token.Type != CssTokenType.Dimension)
        {
            return false;
        }

        double? converted = token.Unit.ToLowerInvariant() switch
        {
            "deg" => token.Number,
            "grad" => token.Number * 0.9,
            "rad" => token.Number * 180 / Math.PI,
            "turn" => token.Number * 360,
            _ => null,
        };
        degrees = converted ?? 0;
        return converted is not null;
    }
}

/// <summary>The slope a <c>font</c> value asks for.</summary>
internal abstract record FontSlopeRequest
{
    private FontSlopeRequest()
    {
    }

    public sealed record Normal : FontSlopeRequest;

    public sealed record Italic : FontSlopeRequest;

    public sealed record Oblique(double Degrees) : FontSlopeRequest;
}
