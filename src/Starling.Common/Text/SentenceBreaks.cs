// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Common.Text;

/// <summary>UAX #29 §5 sentence boundaries. The Sentence_Break property is derived from the
/// general category and the code point lists of UAX #29 Table 4, without the Unicode
/// Character Database files.</summary>
public static class SentenceBreaks
{
    /// <summary>Appends every sentence boundary of <paramref name="text"/> to
    /// <paramref name="boundaries"/> in order, from 0 to the text length. Offsets are UTF-16
    /// indexes and never split a surrogate pair. Empty text has the one boundary 0.</summary>
    public static void Find(string text, List<int> boundaries)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(boundaries);
        boundaries.Add(0);
        if (text.Length == 0)
        {
            return;
        }

        // SB5: Extend and Format characters take the property of the character before them,
        // except after a paragraph separator, so only the other characters are compared.
        var units = new List<(int Index, Property Kind)>();
        for (var i = 0; i < text.Length;)
        {
            // A lone surrogate decodes as U+FFFD and counts as one code unit.
            Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var length);
            var kind = Classify(rune);
            if (kind is not (Property.Extend or Property.Format) || units.Count == 0 || IsParaSep(units[^1].Kind))
            {
                units.Add((i, kind));
            }

            i += length;
        }

        for (var i = 1; i < units.Count; i++)
        {
            if (Breaks(units, i))
            {
                boundaries.Add(units[i].Index);
            }
        }

        boundaries.Add(text.Length);
    }

    // Whether a boundary lies before units[i], after units[i - 1] and its Extend and Format.
    private static bool Breaks(List<(int Index, Property Kind)> units, int i)
    {
        var before = units[i - 1].Kind;
        var after = units[i].Kind;
        if (before == Property.CR && after == Property.LF)
        {
            return false; // SB3
        }

        if (IsParaSep(before))
        {
            return true; // SB4
        }

        if (before == Property.ATerm && after == Property.Numeric)
        {
            return false; // SB6
        }

        if (before == Property.ATerm && after == Property.Upper && i >= 2 && units[i - 2].Kind is Property.Upper or Property.Lower)
        {
            return false; // SB7
        }

        // The SATerm Close* Sp* run that ends at units[i - 1], if any.
        var j = i - 1;
        var spaces = false;
        while (j >= 0 && units[j].Kind == Property.Sp)
        {
            spaces = true;
            j--;
        }

        while (j >= 0 && units[j].Kind == Property.Close)
        {
            j--;
        }

        if (j < 0 || units[j].Kind is not (Property.ATerm or Property.STerm))
        {
            return false; // SB998
        }

        if (units[j].Kind == Property.ATerm && LowerFollows(units, i))
        {
            return false; // SB8
        }

        if (after is Property.SContinue or Property.ATerm or Property.STerm)
        {
            return false; // SB8a
        }

        if (!spaces && (after is Property.Close or Property.Sp || IsParaSep(after)))
        {
            return false; // SB9
        }

        return !(after == Property.Sp || IsParaSep(after)); // SB10, SB11
    }

    // SB8: (¬(OLetter | Upper | Lower | ParaSep | SATerm))* Lower from units[i] on.
    private static bool LowerFollows(List<(int Index, Property Kind)> units, int i)
    {
        for (var k = i; k < units.Count; k++)
        {
            var kind = units[k].Kind;
            if (kind == Property.Lower)
            {
                return true;
            }

            if (kind is Property.OLetter or Property.Upper or Property.ATerm or Property.STerm || IsParaSep(kind))
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsParaSep(Property kind) => kind is Property.Sep or Property.CR or Property.LF;

    private static Property Classify(Rune rune)
    {
        var value = rune.Value;
        switch (value)
        {
            case 0x0D:
                return Property.CR;
            case 0x0A:
                return Property.LF;
            case 0x85 or 0x2028 or 0x2029:
                return Property.Sep;
            case 0x200C or 0x200D or 0xFF9E or 0xFF9F or (>= 0x1F3FB and <= 0x1F3FF):
                return Property.Extend;
            case 0x2E or 0x2024 or 0xFE52 or 0xFF0E:
                return Property.ATerm;
            case 0x22 or 0x27:
                return Property.Close;
            case 0x2C or 0x2D or 0x3A or 0x055D or 0x060C or 0x060D or 0x07F8 or 0x1802 or 0x1808 or 0x2013 or 0x2014
                or 0x3001 or 0xFE10 or 0xFE11 or 0xFE13 or 0xFE31 or 0xFE32 or 0xFE50 or 0xFE51 or 0xFE55 or 0xFE58
                or 0xFE63 or 0xFF0C or 0xFF0D or 0xFF1A or 0xFF64:
                return Property.SContinue;
            case 0x00AA or 0x00BA or (>= 0x02B0 and <= 0x02B8) or 0x02C0 or 0x02C1 or (>= 0x02E0 and <= 0x02E4):
                return Property.Lower;
            case 0x066B or 0x066C:
                return Property.Numeric;
        }

        if (IsSentenceTerminal(value))
        {
            return Property.STerm;
        }

        if (Rune.IsWhiteSpace(rune))
        {
            return Property.Sp;
        }

        return Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark => Property.Extend,
            UnicodeCategory.Format => value == 0x200B ? Property.Other : Property.Format,
            UnicodeCategory.LowercaseLetter => Property.Lower,
            UnicodeCategory.UppercaseLetter or UnicodeCategory.TitlecaseLetter => Property.Upper,
            UnicodeCategory.OtherLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.LetterNumber => Property.OLetter,
            UnicodeCategory.DecimalDigitNumber => Property.Numeric,
            UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation => Property.Close,
            _ => Property.Other,
        };
    }

    // Sentence_Terminal characters other than the ATerm full stops.
    private static bool IsSentenceTerminal(int value) => value switch
    {
        0x21 or 0x3F or 0x0589 or 0x061D or 0x061E or 0x061F or 0x06D4 or 0x0700 or 0x0701 or 0x0702 or 0x07F9
            or 0x0837 or 0x0839 or 0x083D or 0x083E or 0x0964 or 0x0965 or 0x104A or 0x104B or 0x1362 or 0x1367
            or 0x1368 or 0x166E or 0x1735 or 0x1736 or 0x1803 or 0x1809 or 0x1944 or 0x1945 or 0x1B5A or 0x1B5B
            or 0x1B5E or 0x1B5F or 0x1C3B or 0x1C3C or 0x1C7E or 0x1C7F or 0x203C or 0x203D or 0x2047 or 0x2048
            or 0x2049 or 0x2E2E or 0x2E3C or 0x3002 or 0xA4FF or 0xA60E or 0xA60F or 0xA6F3 or 0xA6F7 or 0xA876
            or 0xA877 or 0xA8CE or 0xA8CF or 0xA92F or 0xA9C8 or 0xA9C9 or 0xAAF0 or 0xAAF1 or 0xABEB or 0xFE56
            or 0xFE57 or 0xFF01 or 0xFF1F or 0xFF61 => true,
        >= 0x1AA8 and <= 0x1AAB => true,
        >= 0xAA5D and <= 0xAA5F => true,
        _ => false,
    };

    private enum Property
    {
        Other = 0,
        CR,
        LF,
        Extend,
        Sep,
        Format,
        Sp,
        Lower,
        Upper,
        OLetter,
        Numeric,
        ATerm,
        SContinue,
        STerm,
        Close,
    }
}
