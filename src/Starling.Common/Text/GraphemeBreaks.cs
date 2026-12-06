// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Text;

/// <summary>[UAX #29] §3 extended grapheme cluster boundaries. Offsets are UTF-16 indexes and never split a
/// surrogate pair. The text start and end are always boundaries.</summary>
public static class GraphemeBreaks
{
    /// <summary>The boundary after <paramref name="boundary"/>. <paramref name="boundary"/> must be 0 or a
    /// value this method returned for the same text; iterating this way is linear in the text length. Returns
    /// the text length at or past the end.</summary>
    public static int Next(ReadOnlySpan<char> text, int boundary) => UnicodeSegmentation.Next<Rules>(text, boundary);

    /// <summary>The first boundary after any <paramref name="offset"/>, or the text length.</summary>
    public static int Following(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Following<Rules>(text, offset);

    /// <summary>The last boundary before any <paramref name="offset"/>, or 0.</summary>
    public static int Preceding(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Preceding<Rules>(text, offset);

    /// <summary>True when a boundary falls at <paramref name="index"/>; true outside the text.</summary>
    public static bool IsBoundary(ReadOnlySpan<char> text, int index) => UnicodeSegmentation.IsBoundary<Rules>(text, index);

    internal readonly struct Rules : ISegmentRules
    {
        public static int Next(ReadOnlySpan<char> text, int boundary)
        {
            var current = UnicodeSegmentation.PropertiesAt(text, boundary, out var length);
            var state = State.Start(current);
            for (var i = boundary + length; i < text.Length; i += length)
            {
                var next = UnicodeSegmentation.PropertiesAt(text, i, out length);
                if (!Joins(state, current.Grapheme, next))
                {
                    return i;
                }

                state = state.Advance(next);
                current = next;
            }

            return text.Length;
        }

        public static bool IsSafeBreak(ReadOnlySpan<char> text, int index)
        {
            var before = UnicodeSegmentation.PropertiesBefore(text, index, out _);
            var after = UnicodeSegmentation.PropertiesAt(text, index, out _);
            var left = before.Grapheme;
            var right = after.Grapheme;
            if (left == GraphemeProperty.CR && right == GraphemeProperty.LF)
            {
                return false;
            }

            if (IsControl(left) || IsControl(right))
            {
                return true;
            }

            // Every rule that can join the pair, with the context of GB9c, GB11 and GB12/13 assumed present.
            return !(JoinsHangul(left, right)
                || right is GraphemeProperty.Extend or GraphemeProperty.ZWJ or GraphemeProperty.SpacingMark
                || left == GraphemeProperty.Prepend
                || (after.Conjunct == ConjunctProperty.Consonant && before.Conjunct is ConjunctProperty.Extend or ConjunctProperty.Linker)
                || (left == GraphemeProperty.ZWJ && after.IsExtendedPictographic)
                || (left == GraphemeProperty.RegionalIndicator && right == GraphemeProperty.RegionalIndicator));
        }

        private static bool Joins(State state, GraphemeProperty left, SegmentationProperties next)
        {
            var right = next.Grapheme;
            if (left == GraphemeProperty.CR && right == GraphemeProperty.LF)
            {
                return true; // GB3
            }

            if (IsControl(left) || IsControl(right))
            {
                return false; // GB4, GB5
            }

            if (JoinsHangul(left, right))
            {
                return true; // GB6, GB7, GB8
            }

            if (right is GraphemeProperty.Extend or GraphemeProperty.ZWJ or GraphemeProperty.SpacingMark || left == GraphemeProperty.Prepend)
            {
                return true; // GB9, GB9a, GB9b
            }

            if (state.Conjunct == ConjunctRun.AfterLinker && next.Conjunct == ConjunctProperty.Consonant)
            {
                return true; // GB9c
            }

            if (state.Emoji == EmojiRun.AfterZwj && next.IsExtendedPictographic)
            {
                return true; // GB11
            }

            return right == GraphemeProperty.RegionalIndicator && state.RegionalIndicators % 2 == 1; // GB12, GB13
        }

        private static bool IsControl(GraphemeProperty p) => p is GraphemeProperty.Control or GraphemeProperty.CR or GraphemeProperty.LF;

        private static bool JoinsHangul(GraphemeProperty left, GraphemeProperty right) => left switch
        {
            GraphemeProperty.L => right is GraphemeProperty.L or GraphemeProperty.V or GraphemeProperty.LV or GraphemeProperty.LVT,
            GraphemeProperty.LV or GraphemeProperty.V => right is GraphemeProperty.V or GraphemeProperty.T,
            GraphemeProperty.LVT or GraphemeProperty.T => right == GraphemeProperty.T,
            _ => false,
        };
    }

    // GB11: \p{Extended_Pictographic} Extend* ZWJ.
    private enum EmojiRun : byte
    {
        None = 0,
        Pictographic,
        AfterZwj,
    }

    // GB9c: InCB=Consonant followed by InCB Extend and Linker characters, with or without a Linker yet.
    private enum ConjunctRun : byte
    {
        None = 0,
        Consonant,
        AfterLinker,
    }

    // The context that the rules read from the code points already scanned.
    private readonly record struct State(EmojiRun Emoji, ConjunctRun Conjunct, int RegionalIndicators)
    {
        public static State Start(SegmentationProperties first) => new State(EmojiRun.None, ConjunctRun.None, 0).Advance(first);

        public State Advance(SegmentationProperties next)
        {
            var emoji = next.IsExtendedPictographic ? EmojiRun.Pictographic
                : Emoji == EmojiRun.Pictographic && next.Grapheme == GraphemeProperty.Extend ? EmojiRun.Pictographic
                : Emoji == EmojiRun.Pictographic && next.Grapheme == GraphemeProperty.ZWJ ? EmojiRun.AfterZwj
                : EmojiRun.None;
            var conjunct = next.Conjunct switch
            {
                ConjunctProperty.Consonant => ConjunctRun.Consonant,
                ConjunctProperty.Linker when Conjunct != ConjunctRun.None => ConjunctRun.AfterLinker,
                ConjunctProperty.Extend => Conjunct,
                _ => ConjunctRun.None,
            };
            var regional = next.Grapheme == GraphemeProperty.RegionalIndicator ? RegionalIndicators + 1 : 0;
            return new State(emoji, conjunct, regional);
        }
    }
}
