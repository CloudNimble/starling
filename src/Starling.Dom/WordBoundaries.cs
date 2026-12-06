// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Dom;

/// <summary>The UAX #29 word break property of a code point.</summary>
internal enum WordBreakProperty : byte
{
    Other = 0,
    CR,
    LF,
    Newline,
    Extend,
    ZWJ,
    RegionalIndicator,
    Format,
    Katakana,
    HebrewLetter,
    ALetter,
    SingleQuote,
    DoubleQuote,
    MidNumLet,
    MidLetter,
    MidNum,
    Numeric,
    ExtendNumLet,
    WSegSpace,
}

/// <summary>[UAX #29] word boundaries, and the word stops that caret movement and word deletion use in text
/// controls and editing hosts. Offsets are UTF-16 indexes.</summary>
internal static partial class WordBoundaries
{
    private const byte ExtendedPictographic = 0x80;

    /// <summary>True when a word boundary falls at <paramref name="index"/>. Offsets inside a surrogate pair are
    /// never boundaries.</summary>
    public static bool IsBoundary(ReadOnlySpan<char> text, int index)
    {
        if (index <= 0 || index >= text.Length)
        {
            return true;
        }

        if (char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]))
        {
            return false;
        }

        var before = Before(text, index);
        var after = At(text, index);
        var pb = Property(before);
        var nb = Property(after);

        // WB3, WB3a, WB3b.
        if (pb == WordBreakProperty.CR && nb == WordBreakProperty.LF)
        {
            return false;
        }

        if (IsNewline(pb) || IsNewline(nb))
        {
            return true;
        }

        // WB3c, WB3d, WB4.
        if (pb == WordBreakProperty.ZWJ && IsExtendedPictographic(after))
        {
            return false;
        }

        if (pb == WordBreakProperty.WSegSpace && nb == WordBreakProperty.WSegSpace)
        {
            return false;
        }

        if (IsIgnored(nb))
        {
            return false;
        }

        var leftIndex = SkipIgnoredBackward(text, index, out var left);
        var right = nb;
        var rightNext = NextProperty(text, index + after.Utf16SequenceLength);
        var leftPrevious = leftIndex < 0 ? (WordBreakProperty?)null : PreviousProperty(text, leftIndex);
        if (IsAHLetter(left) && IsAHLetter(right))
        {
            return false;
        }

        if (IsAHLetter(left) && IsMidLetterQ(right) && rightNext is { } r6 && IsAHLetter(r6))
        {
            return false;
        }

        if (leftPrevious is { } l7 && IsAHLetter(l7) && IsMidLetterQ(left) && IsAHLetter(right))
        {
            return false;
        }

        if (left == WordBreakProperty.HebrewLetter && right == WordBreakProperty.SingleQuote)
        {
            return false;
        }

        if (left == WordBreakProperty.HebrewLetter && right == WordBreakProperty.DoubleQuote
            && rightNext == WordBreakProperty.HebrewLetter)
        {
            return false;
        }

        if (leftPrevious == WordBreakProperty.HebrewLetter && left == WordBreakProperty.DoubleQuote
            && right == WordBreakProperty.HebrewLetter)
        {
            return false;
        }

        if ((left == WordBreakProperty.Numeric || IsAHLetter(left)) && right == WordBreakProperty.Numeric)
        {
            return false;
        }

        if (left == WordBreakProperty.Numeric && IsAHLetter(right))
        {
            return false;
        }

        if (leftPrevious == WordBreakProperty.Numeric && IsMidNumQ(left) && right == WordBreakProperty.Numeric)
        {
            return false;
        }

        if (left == WordBreakProperty.Numeric && IsMidNumQ(right) && rightNext == WordBreakProperty.Numeric)
        {
            return false;
        }

        if (left == WordBreakProperty.Katakana && right == WordBreakProperty.Katakana)
        {
            return false;
        }

        if (left is WordBreakProperty.Numeric or WordBreakProperty.Katakana or WordBreakProperty.ExtendNumLet
            || IsAHLetter(left))
        {
            if (right == WordBreakProperty.ExtendNumLet)
            {
                return false;
            }
        }

        if (left == WordBreakProperty.ExtendNumLet
            && (IsAHLetter(right) || right is WordBreakProperty.Numeric or WordBreakProperty.Katakana))
        {
            return false;
        }

        // WB15 and WB16: regional indicators pair up.
        if (left == WordBreakProperty.RegionalIndicator && right == WordBreakProperty.RegionalIndicator)
        {
            return CountRegionalIndicatorsBefore(text, index) % 2 == 0;
        }

        return true;
    }

    /// <summary>The start of the word at or before <paramref name="offset"/>: the caret skips non-word text
    /// backward, then moves to the start of the word it reaches, or to 0.</summary>
    public static int PreviousWordStart(string text, int offset)
    {
        var position = Math.Clamp(offset, 0, text.Length);
        while (position > 0)
        {
            var start = PreviousBoundary(text, position);
            if (IsWordSegment(text.AsSpan(start, position - start)))
            {
                return start;
            }

            position = start;
        }

        return 0;
    }

    /// <summary>The end of the word at or after <paramref name="offset"/>: the caret skips non-word text, then
    /// moves to the end of the word it reaches, or to the end of the text. macOS moves this way.</summary>
    public static int NextWordEnd(string text, int offset)
    {
        var position = Math.Clamp(offset, 0, text.Length);
        while (position < text.Length)
        {
            var end = NextBoundary(text, position);
            if (IsWordSegment(text.AsSpan(position, end - position)))
            {
                return end;
            }

            position = end;
        }

        return text.Length;
    }

    /// <summary>The start of the next word after <paramref name="offset"/>: the caret leaves the word,
    /// punctuation or line break it is at, then skips white space. Windows moves this way.</summary>
    public static int NextWordStart(string text, int offset)
    {
        var position = Math.Clamp(offset, 0, text.Length);
        if (position < text.Length && !IsSpaceSegment(text, position, out var end))
        {
            position = end;
        }

        while (position < text.Length && IsSpaceSegment(text, position, out var next))
        {
            position = next;
        }

        return position;
    }

    // True when the segment at position is white space other than a line break. Returns the segment's end.
    private static bool IsSpaceSegment(string text, int position, out int end)
    {
        end = NextBoundary(text, position);
        return text[position] is not ('\n' or '\r') && Rune.IsWhiteSpace(At(text, position));
    }

    /// <summary>The next word boundary after <paramref name="offset"/>, or the end.</summary>
    public static int NextBoundary(ReadOnlySpan<char> text, int offset)
    {
        for (var i = Math.Max(offset, 0) + 1; i < text.Length; i++)
        {
            if (IsBoundary(text, i))
            {
                return i;
            }
        }

        return text.Length;
    }

    /// <summary>The previous word boundary before <paramref name="offset"/>, or 0.</summary>
    public static int PreviousBoundary(ReadOnlySpan<char> text, int offset)
    {
        for (var i = Math.Min(offset, text.Length) - 1; i > 0; i--)
        {
            if (IsBoundary(text, i))
            {
                return i;
            }
        }

        return 0;
    }

    // A segment that holds a letter, digit or connector punctuation is a word, as Chrome and Firefox treat it.
    private static bool IsWordSegment(ReadOnlySpan<char> segment)
    {
        foreach (var rune in segment.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.ConnectorPunctuation)
            {
                return true;
            }
        }

        return false;
    }

    private static WordBreakProperty Property(Rune rune) => (WordBreakProperty)(Lookup(rune.Value) & ~ExtendedPictographic);

    private static bool IsExtendedPictographic(Rune rune) => (Lookup(rune.Value) & ExtendedPictographic) != 0;

    private static byte Lookup(int code)
    {
        var starts = RangeStarts;
        var index = starts.BinarySearch(code);
        return RangeValues[index >= 0 ? index : ~index - 1];
    }

    private static bool IsNewline(WordBreakProperty p) => p is WordBreakProperty.CR or WordBreakProperty.LF or WordBreakProperty.Newline;

    private static bool IsIgnored(WordBreakProperty p) => p is WordBreakProperty.Extend or WordBreakProperty.Format or WordBreakProperty.ZWJ;

    private static bool IsAHLetter(WordBreakProperty p) => p is WordBreakProperty.ALetter or WordBreakProperty.HebrewLetter;

    private static bool IsMidLetterQ(WordBreakProperty p) => p is WordBreakProperty.MidLetter or WordBreakProperty.MidNumLet or WordBreakProperty.SingleQuote;

    private static bool IsMidNumQ(WordBreakProperty p) => p is WordBreakProperty.MidNum or WordBreakProperty.MidNumLet or WordBreakProperty.SingleQuote;

    private static Rune At(ReadOnlySpan<char> text, int index)
        => Rune.DecodeFromUtf16(text[index..], out var rune, out _) == System.Buffers.OperationStatus.Done ? rune : Rune.ReplacementChar;

    private static Rune Before(ReadOnlySpan<char> text, int index)
        => Rune.DecodeLastFromUtf16(text[..index], out var rune, out _) == System.Buffers.OperationStatus.Done ? rune : Rune.ReplacementChar;

    // WB4: the property of the last code point before index that Extend, Format and ZWJ attach to. Returns the
    // index where that code point starts, or -1 when the run reaches the start or a line break, in which case the
    // code point just before index stands alone.
    private static int SkipIgnoredBackward(ReadOnlySpan<char> text, int index, out WordBreakProperty property)
    {
        var position = index;
        while (position > 0)
        {
            var rune = Before(text, position);
            var p = Property(rune);
            position -= rune.Utf16SequenceLength;
            if (!IsIgnored(p))
            {
                if (IsNewline(p) && position + rune.Utf16SequenceLength != index)
                {
                    break;
                }

                property = p;
                return position;
            }
        }

        property = Property(Before(text, index));
        return -1;
    }

    // The property of the first code point at or after index that is not Extend, Format or ZWJ, or null at the end.
    private static WordBreakProperty? NextProperty(ReadOnlySpan<char> text, int index)
    {
        while (index < text.Length)
        {
            var rune = At(text, index);
            var p = Property(rune);
            if (!IsIgnored(p))
            {
                return p;
            }

            index += rune.Utf16SequenceLength;
        }

        return null;
    }

    // The property of the last code point before index that is not Extend, Format or ZWJ, or null at the start.
    private static WordBreakProperty? PreviousProperty(ReadOnlySpan<char> text, int index)
    {
        while (index > 0)
        {
            var rune = Before(text, index);
            var p = Property(rune);
            if (!IsIgnored(p))
            {
                return p;
            }

            index -= rune.Utf16SequenceLength;
        }

        return null;
    }

    private static int CountRegionalIndicatorsBefore(ReadOnlySpan<char> text, int index)
    {
        var count = 0;
        while (index > 0)
        {
            var rune = Before(text, index);
            var p = Property(rune);
            index -= rune.Utf16SequenceLength;
            if (p == WordBreakProperty.RegionalIndicator)
            {
                count++;
            }
            else if (!IsIgnored(p))
            {
                break;
            }
        }

        return count;
    }
}
