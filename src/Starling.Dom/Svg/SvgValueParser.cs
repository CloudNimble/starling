// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

namespace Starling.Dom.Svg;

/// <summary>
/// Parses and serializes the microsyntaxes of reflected SVG attributes: CSS
/// <c>&lt;number&gt;</c>, lengths, angles and their space- or comma-separated
/// lists. Every scan is a loop over the input.
/// </summary>
public static class SvgValueParser
{
    /// <summary>Reads a CSS <c>&lt;number&gt;</c> at <paramref name="index"/> and
    /// advances past it. Leaves <paramref name="index"/> unchanged on failure.</summary>
    public static bool TryReadNumber(ReadOnlySpan<char> text, ref int index, out double value)
    {
        value = 0;
        int i = index;
        if (i < text.Length && text[i] is '+' or '-')
        {
            i++;
        }

        int integerStart = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        bool digits = i > integerStart;
        if (i + 1 < text.Length && text[i] == '.' && char.IsAsciiDigit(text[i + 1]))
        {
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            digits = true;
        }

        if (!digits)
        {
            return false;
        }

        // CSS Syntax §4.3.12: an exponent needs at least one digit, else the
        // "e" starts a unit such as em or ex.
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            int j = i + 1;
            if (j < text.Length && text[j] is '+' or '-')
            {
                j++;
            }

            if (j < text.Length && char.IsAsciiDigit(text[j]))
            {
                while (j < text.Length && char.IsAsciiDigit(text[j]))
                {
                    j++;
                }

                i = j;
            }
        }

        if (!double.TryParse(text[index..i], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value))
        {
            value = 0;
            return false;
        }

        index = i;
        return true;
    }

    /// <summary>Parses a whole value that is one CSS <c>&lt;number&gt;</c>, with
    /// optional surrounding whitespace.</summary>
    public static bool TryParseNumber(string? text, out float value)
    {
        value = 0;
        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        if (!TryReadNumber(span, ref i, out double number) || SkipWhitespace(span, i) != span.Length || !float.IsFinite((float)number))
        {
            return false;
        }

        value = (float)number;
        return true;
    }

    /// <summary>Parses a <c>&lt;number&gt;</c> or a <c>&lt;percentage&gt;</c>,
    /// which gives the number divided by 100.</summary>
    public static bool TryParseNumberOrPercentage(string? text, out float value)
    {
        value = 0;
        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        if (!TryReadNumber(span, ref i, out double number))
        {
            return false;
        }

        if (i < span.Length && span[i] == '%')
        {
            number /= 100;
            i++;
        }

        if (SkipWhitespace(span, i) != span.Length || !float.IsFinite((float)number))
        {
            return false;
        }

        value = (float)number;
        return true;
    }

    /// <summary>Parses <c>[ &lt;number&gt; | &lt;length&gt; | &lt;percentage&gt; ]</c>
    /// with one of the units that <see cref="SvgLengthUnit"/> names.</summary>
    public static bool TryParseLength(string? text, out SvgLengthValue value)
    {
        value = default;
        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        if (!TryReadLength(span, ref i, out value))
        {
            return false;
        }

        return SkipWhitespace(span, i) == span.Length;
    }

    private static bool TryReadLength(ReadOnlySpan<char> span, ref int index, out SvgLengthValue value)
    {
        value = default;
        int i = index;
        if (!TryReadNumber(span, ref i, out double number) || !float.IsFinite((float)number))
        {
            return false;
        }

        int unitStart = i;
        while (i < span.Length && (char.IsAsciiLetter(span[i]) || span[i] == '%'))
        {
            i++;
        }

        if (!TryUnit(span[unitStart..i], out var unit))
        {
            return false;
        }

        value = new SvgLengthValue((float)number, unit);
        index = i;
        return true;
    }

    private static bool TryUnit(ReadOnlySpan<char> unit, out SvgLengthUnit kind)
    {
        // CSS units are ASCII case-insensitive.
        kind = unit.Length switch
        {
            0 => SvgLengthUnit.Number,
            _ when unit.SequenceEqual("%") => SvgLengthUnit.Percentage,
            _ when unit.Equals("em", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Ems,
            _ when unit.Equals("ex", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Exs,
            _ when unit.Equals("px", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Px,
            _ when unit.Equals("cm", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Cm,
            _ when unit.Equals("mm", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Mm,
            _ when unit.Equals("in", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.In,
            _ when unit.Equals("pt", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Pt,
            _ when unit.Equals("pc", StringComparison.OrdinalIgnoreCase) => SvgLengthUnit.Pc,
            _ => SvgLengthUnit.Unknown,
        };
        return kind != SvgLengthUnit.Unknown;
    }

    /// <summary>Parses <c>[ &lt;number&gt; | &lt;angle&gt; ]</c> with a deg, rad
    /// or grad unit.</summary>
    public static bool TryParseAngle(string? text, out SvgAngleValue value)
    {
        value = default;
        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        if (!TryReadNumber(span, ref i, out double number) || !float.IsFinite((float)number))
        {
            return false;
        }

        int unitStart = i;
        while (i < span.Length && char.IsAsciiLetter(span[i]))
        {
            i++;
        }

        var unit = span[unitStart..i];
        SvgAngleUnit kind = unit.Length switch
        {
            0 => SvgAngleUnit.Unspecified,
            _ when unit.Equals("deg", StringComparison.OrdinalIgnoreCase) => SvgAngleUnit.Deg,
            _ when unit.Equals("rad", StringComparison.OrdinalIgnoreCase) => SvgAngleUnit.Rad,
            _ when unit.Equals("grad", StringComparison.OrdinalIgnoreCase) => SvgAngleUnit.Grad,
            _ => SvgAngleUnit.Unknown,
        };
        if (kind == SvgAngleUnit.Unknown || SkipWhitespace(span, i) != span.Length)
        {
            return false;
        }

        value = new SvgAngleValue((float)number, kind);
        return true;
    }

    /// <summary>Parses a list of numbers separated by whitespace or one comma.
    /// Null when the text is not such a list.</summary>
    public static List<float>? ParseNumberList(string? text)
    {
        var result = new List<float>();
        if (text is null)
        {
            return result;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        while (i < span.Length)
        {
            if (!TryReadNumber(span, ref i, out double number) || !float.IsFinite((float)number))
            {
                return null;
            }

            result.Add((float)number);
            if (!TrySkipSeparator(span, ref i))
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>Parses a list of lengths separated by whitespace or one comma.
    /// Null when the text is not such a list.</summary>
    public static List<SvgLengthValue>? ParseLengthList(string? text)
    {
        var result = new List<SvgLengthValue>();
        if (text is null)
        {
            return result;
        }

        var span = text.AsSpan();
        int i = SkipWhitespace(span, 0);
        while (i < span.Length)
        {
            if (!TryReadLength(span, ref i, out var length))
            {
                return null;
            }

            result.Add(length);
            if (!TrySkipSeparator(span, ref i))
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>Skips the comma-wsp after a list item. False when the item is
    /// followed by something else, or by a comma that ends the list.</summary>
    public static bool TrySkipSeparator(ReadOnlySpan<char> span, ref int index)
    {
        int i = SkipWhitespace(span, index);
        if (i < span.Length && span[i] == ',')
        {
            i = SkipWhitespace(span, i + 1);
            if (i == span.Length)
            {
                return false;
            }
        }
        else if (i < span.Length && i == index)
        {
            return false;
        }

        index = i;
        return true;
    }

    public static int SkipWhitespace(ReadOnlySpan<char> span, int index)
    {
        while (index < span.Length && span[index] is ' ' or '\t' or '\n' or '\r' or '\f')
        {
            index++;
        }

        return index;
    }

    /// <summary>The shortest text that parses back to <paramref name="value"/>
    /// as a CSS <c>&lt;number&gt;</c>.</summary>
    public static string FormatNumber(float value) =>
        value == 0 ? "0" : value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>The shortest text that parses back to <paramref name="value"/>.</summary>
    public static string FormatNumber(double value) =>
        value == 0 ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
}
