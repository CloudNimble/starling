// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Text;

/// <summary>[UAX #29] §4 default word boundaries, without locale tailoring. Offsets are UTF-16 indexes and
/// never split a surrogate pair. The text start and end are always boundaries.</summary>
public static class WordBreaks
{
    /// <inheritdoc cref="GraphemeBreaks.Next"/>
    public static int Next(ReadOnlySpan<char> text, int boundary) => UnicodeSegmentation.Next<Rules>(text, boundary);

    /// <inheritdoc cref="GraphemeBreaks.Following"/>
    public static int Following(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Following<Rules>(text, offset);

    /// <inheritdoc cref="GraphemeBreaks.Preceding"/>
    public static int Preceding(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Preceding<Rules>(text, offset);

    /// <inheritdoc cref="GraphemeBreaks.IsBoundary"/>
    public static bool IsBoundary(ReadOnlySpan<char> text, int index) => UnicodeSegmentation.IsBoundary<Rules>(text, index);

    internal readonly struct Rules : ISegmentRules
    {
        // The scan keeps the WB4 view of the text: each unit is a code point with the Extend, Format and ZWJ
        // characters after it, and the rules compare unit properties.
        public static int Next(ReadOnlySpan<char> text, int boundary)
        {
            var first = UnicodeSegmentation.PropertiesAt(text, boundary, out var length);
            var raw = first.Word;
            var left = raw;
            WordProperty? leftPrevious = null;
            var regional = left == WordProperty.RegionalIndicator ? 1 : 0;
            for (var i = boundary + length; i < text.Length; i += length)
            {
                var next = UnicodeSegmentation.PropertiesAt(text, i, out length);
                var right = next.Word;
                var previousRaw = raw;
                raw = right;
                if (previousRaw == WordProperty.CR && right == WordProperty.LF)
                {
                    continue; // WB3
                }

                if (IsNewline(previousRaw) || IsNewline(right))
                {
                    return i; // WB3a, WB3b
                }

                var joined = (previousRaw == WordProperty.ZWJ && next.IsExtendedPictographic) // WB3c
                    || (previousRaw == WordProperty.WSegSpace && right == WordProperty.WSegSpace); // WB3d
                if (!joined && IsIgnored(right))
                {
                    continue; // WB4: the character joins the current unit.
                }

                if (!joined && !UnitsJoin(text, i + length, leftPrevious, left, right, regional))
                {
                    return i;
                }

                regional = right == WordProperty.RegionalIndicator ? regional + 1 : 0;
                leftPrevious = left;
                left = right;
            }

            return text.Length;
        }

        public static bool IsSafeBreak(ReadOnlySpan<char> text, int index)
        {
            var left = UnicodeSegmentation.PropertiesBefore(text, index, out _).Word;
            var right = UnicodeSegmentation.PropertiesAt(text, index, out _).Word;
            if (left == WordProperty.CR && right == WordProperty.LF)
            {
                return false;
            }

            if (IsNewline(left) || IsNewline(right))
            {
                return true;
            }

            // An ignored character on the left takes the property of an earlier one, so it gives no answer.
            if (IsIgnored(left) || IsIgnored(right))
            {
                return false;
            }

            return !MayJoin(left, right);
        }

        // WB5 to WB16 between the unit ending before the right character and the unit it starts. The text
        // after the right character, from index after, supplies the lookahead of WB6, WB7b and WB12.
        private static bool UnitsJoin(ReadOnlySpan<char> text, int after, WordProperty? leftPrevious, WordProperty left, WordProperty right, int regional)
        {
            if (IsAHLetter(left) && IsAHLetter(right))
            {
                return true; // WB5
            }

            if (IsAHLetter(left) && IsMidLetterQ(right) && NextUnit(text, after) is { } r6 && IsAHLetter(r6))
            {
                return true; // WB6
            }

            if (leftPrevious is { } l7 && IsAHLetter(l7) && IsMidLetterQ(left) && IsAHLetter(right))
            {
                return true; // WB7
            }

            if (left == WordProperty.HebrewLetter && right == WordProperty.SingleQuote)
            {
                return true; // WB7a
            }

            if (left == WordProperty.HebrewLetter && right == WordProperty.DoubleQuote && NextUnit(text, after) == WordProperty.HebrewLetter)
            {
                return true; // WB7b
            }

            if (leftPrevious == WordProperty.HebrewLetter && left == WordProperty.DoubleQuote && right == WordProperty.HebrewLetter)
            {
                return true; // WB7c
            }

            if ((left == WordProperty.Numeric || IsAHLetter(left)) && right == WordProperty.Numeric)
            {
                return true; // WB8, WB9
            }

            if (left == WordProperty.Numeric && IsAHLetter(right))
            {
                return true; // WB10
            }

            if (leftPrevious == WordProperty.Numeric && IsMidNumQ(left) && right == WordProperty.Numeric)
            {
                return true; // WB11
            }

            if (left == WordProperty.Numeric && IsMidNumQ(right) && NextUnit(text, after) == WordProperty.Numeric)
            {
                return true; // WB12
            }

            if (left == WordProperty.Katakana && right == WordProperty.Katakana)
            {
                return true; // WB13
            }

            if (right == WordProperty.ExtendNumLet && (IsAHLetter(left) || left is WordProperty.Numeric or WordProperty.Katakana or WordProperty.ExtendNumLet))
            {
                return true; // WB13a
            }

            if (left == WordProperty.ExtendNumLet && (IsAHLetter(right) || right is WordProperty.Numeric or WordProperty.Katakana))
            {
                return true; // WB13b
            }

            return left == WordProperty.RegionalIndicator && right == WordProperty.RegionalIndicator && regional % 2 == 1; // WB15, WB16
        }

        // The pairs of unit properties that some rule from WB5 to WB16 can join.
        private static bool MayJoin(WordProperty left, WordProperty right)
            => (IsAHLetter(left) && (IsAHLetter(right) || IsMidLetterQ(right) || right is WordProperty.Numeric or WordProperty.DoubleQuote))
                || (IsMidLetterQ(left) && IsAHLetter(right))
                || (left == WordProperty.DoubleQuote && right == WordProperty.HebrewLetter)
                || (left == WordProperty.Numeric && (right == WordProperty.Numeric || IsAHLetter(right) || IsMidNumQ(right)))
                || (IsMidNumQ(left) && right == WordProperty.Numeric)
                || (left == WordProperty.Katakana && right == WordProperty.Katakana)
                || (right == WordProperty.ExtendNumLet && (IsAHLetter(left) || left is WordProperty.Numeric or WordProperty.Katakana or WordProperty.ExtendNumLet))
                || (left == WordProperty.ExtendNumLet && (IsAHLetter(right) || right is WordProperty.Numeric or WordProperty.Katakana))
                || (left == WordProperty.RegionalIndicator && right == WordProperty.RegionalIndicator)
                || (left == WordProperty.WSegSpace && right == WordProperty.WSegSpace);

        // The property of the first character at or after index that WB4 does not attach, or null at the end.
        private static WordProperty? NextUnit(ReadOnlySpan<char> text, int index)
        {
            while (index < text.Length)
            {
                var p = UnicodeSegmentation.PropertiesAt(text, index, out var length).Word;
                if (!IsIgnored(p))
                {
                    return p;
                }

                index += length;
            }

            return null;
        }

        private static bool IsNewline(WordProperty p) => p is WordProperty.CR or WordProperty.LF or WordProperty.Newline;

        private static bool IsIgnored(WordProperty p) => p is WordProperty.Extend or WordProperty.Format or WordProperty.ZWJ;

        private static bool IsAHLetter(WordProperty p) => p is WordProperty.ALetter or WordProperty.HebrewLetter;

        private static bool IsMidLetterQ(WordProperty p) => p is WordProperty.MidLetter or WordProperty.MidNumLet or WordProperty.SingleQuote;

        private static bool IsMidNumQ(WordProperty p) => p is WordProperty.MidNum or WordProperty.MidNumLet or WordProperty.SingleQuote;
    }
}
