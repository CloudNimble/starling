// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Text;

/// <summary>The UAX #29 Grapheme_Cluster_Break property.</summary>
internal enum GraphemeProperty : byte
{
    Other = 0,
    CR,
    LF,
    Control,
    Extend,
    ZWJ,
    RegionalIndicator,
    Prepend,
    SpacingMark,
    L,
    V,
    T,
    LV,
    LVT,
}

/// <summary>The Indic_Conjunct_Break property that rule GB9c reads.</summary>
internal enum ConjunctProperty : byte
{
    None = 0,
    Consonant,
    Extend,
    Linker,
}

/// <summary>The UAX #29 Word_Break property.</summary>
internal enum WordProperty : byte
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

/// <summary>The UAX #29 Sentence_Break property.</summary>
internal enum SentenceProperty : byte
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

/// <summary>The segmentation properties of one code point, packed as tools/gen-unicode-segmentation.py
/// writes them.</summary>
internal readonly record struct SegmentationProperties(ushort Bits)
{
    public GraphemeProperty Grapheme => (GraphemeProperty)(Bits & 0xF);

    public ConjunctProperty Conjunct => (ConjunctProperty)((Bits >> 4) & 0x3);

    public bool IsExtendedPictographic => (Bits & 0x40) != 0;

    public WordProperty Word => (WordProperty)((Bits >> 7) & 0x1F);

    public SentenceProperty Sentence => (SentenceProperty)(Bits >> 12);
}

/// <summary>The rules of one granularity. <see cref="Next"/> scans forward from a known boundary, and
/// <see cref="IsSafeBreak"/> recognises a boundary from local context alone, so random access can resume
/// scanning there.</summary>
internal interface ISegmentRules
{
    /// <summary>The first boundary after <paramref name="boundary"/>, which must be a boundary below the
    /// text length.</summary>
    static abstract int Next(ReadOnlySpan<char> text, int boundary);

    /// <summary>True only when <paramref name="index"/>, strictly inside the text and not inside a surrogate
    /// pair, is a boundary whatever text comes before the preceding code point.</summary>
    static abstract bool IsSafeBreak(ReadOnlySpan<char> text, int index);
}

internal static partial class UnicodeSegmentation
{
    public static SegmentationProperties Properties(int codePoint)
    {
        if (codePoint < 0x10000)
        {
            var block = BmpBlockIndex[codePoint >> BlockBits];
            return new SegmentationProperties(BmpBlocks[(block << BlockBits) | (codePoint & ((1 << BlockBits) - 1))]);
        }

        var index = SupplementaryStarts.BinarySearch(codePoint);
        return new SegmentationProperties(SupplementaryValues[index >= 0 ? index : ~index - 1]);
    }

    /// <summary>The code point at <paramref name="index"/>. An unpaired surrogate is its own code point, as
    /// the UAX #29 test data treats it.</summary>
    public static int CodePointAt(ReadOnlySpan<char> text, int index, out int length)
    {
        var c = text[index];
        if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            length = 2;
            return char.ConvertToUtf32(c, text[index + 1]);
        }

        length = 1;
        return c;
    }

    /// <inheritdoc cref="CodePointAt"/>
    public static int CodePointBefore(ReadOnlySpan<char> text, int index, out int length)
    {
        var c = text[index - 1];
        if (char.IsLowSurrogate(c) && index >= 2 && char.IsHighSurrogate(text[index - 2]))
        {
            length = 2;
            return char.ConvertToUtf32(text[index - 2], c);
        }

        length = 1;
        return c;
    }

    public static SegmentationProperties PropertiesAt(ReadOnlySpan<char> text, int index, out int length)
        => Properties(CodePointAt(text, index, out length));

    public static SegmentationProperties PropertiesBefore(ReadOnlySpan<char> text, int index, out int length)
        => Properties(CodePointBefore(text, index, out length));

    public static bool IsInsidePair(ReadOnlySpan<char> text, int index)
        => index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);

    /// <summary>The boundaries around the code unit at <paramref name="index"/>, which must lie inside the
    /// text. Scanning resumes at the nearest safe break at or before it.</summary>
    public static (int Start, int End) Containing<TRules>(ReadOnlySpan<char> text, int index)
        where TRules : ISegmentRules
    {
        var start = index;
        while (start > 0 && (IsInsidePair(text, start) || !TRules.IsSafeBreak(text, start)))
        {
            start--;
        }

        while (true)
        {
            var end = TRules.Next(text, start);
            if (end > index)
            {
                return (start, end);
            }

            start = end;
        }
    }

    public static int Following<TRules>(ReadOnlySpan<char> text, int offset)
        where TRules : ISegmentRules
    {
        if (offset >= text.Length)
        {
            return text.Length;
        }

        return Containing<TRules>(text, Math.Max(offset, 0)).End;
    }

    public static int Preceding<TRules>(ReadOnlySpan<char> text, int offset)
        where TRules : ISegmentRules
    {
        if (offset <= 0 || text.Length == 0)
        {
            return 0;
        }

        return Containing<TRules>(text, Math.Min(offset, text.Length) - 1).Start;
    }

    public static bool IsBoundary<TRules>(ReadOnlySpan<char> text, int index)
        where TRules : ISegmentRules
    {
        if (index <= 0 || index >= text.Length)
        {
            return true;
        }

        return !IsInsidePair(text, index) && Containing<TRules>(text, index).Start == index;
    }

    public static int Next<TRules>(ReadOnlySpan<char> text, int boundary)
        where TRules : ISegmentRules
        => boundary >= text.Length ? text.Length : TRules.Next(text, Math.Max(boundary, 0));
}
