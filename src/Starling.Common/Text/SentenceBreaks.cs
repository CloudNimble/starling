// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Text;

/// <summary>[UAX #29] §5 default sentence boundaries, without locale tailoring. Offsets are UTF-16 indexes and
/// never split a surrogate pair. The text start and end are always boundaries.</summary>
public static class SentenceBreaks
{
    /// <inheritdoc cref="GraphemeBreaks.Next"/>
    public static int Next(ReadOnlySpan<char> text, int boundary) => UnicodeSegmentation.Next<Rules>(text, boundary);

    /// <inheritdoc cref="GraphemeBreaks.Following"/>
    public static int Following(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Following<Rules>(text, offset);

    /// <inheritdoc cref="GraphemeBreaks.Preceding"/>
    public static int Preceding(ReadOnlySpan<char> text, int offset) => UnicodeSegmentation.Preceding<Rules>(text, offset);

    /// <inheritdoc cref="GraphemeBreaks.IsBoundary"/>
    public static bool IsBoundary(ReadOnlySpan<char> text, int index) => UnicodeSegmentation.IsBoundary<Rules>(text, index);

    /// <summary>Appends every sentence boundary of <paramref name="text"/> to <paramref name="boundaries"/> in
    /// order, from 0 to the text length. Empty text has the one boundary 0.</summary>
    public static void Find(string text, List<int> boundaries)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(boundaries);
        boundaries.Add(0);
        for (var boundary = 0; boundary < text.Length;)
        {
            boundary = Rules.Next(text, boundary);
            boundaries.Add(boundary);
        }
    }

    internal readonly struct Rules : ISegmentRules
    {
        // The scan keeps the SB5 view of the text: Extend and Format characters join the unit before them,
        // except at the start and after a paragraph separator, and the rules compare unit properties.
        public static int Next(ReadOnlySpan<char> text, int boundary)
        {
            var left = UnicodeSegmentation.PropertiesAt(text, boundary, out var length).Sentence;
            var run = TerminatorRun.None.Advance(null, left);
            for (var i = boundary + length; i < text.Length; i += length)
            {
                var right = UnicodeSegmentation.PropertiesAt(text, i, out length).Sentence;
                if (left == SentenceProperty.CR && right == SentenceProperty.LF)
                {
                    left = right; // SB3
                    continue;
                }

                if (IsParaSep(left))
                {
                    return i; // SB4
                }

                if (right is SentenceProperty.Extend or SentenceProperty.Format)
                {
                    continue; // SB5
                }

                if (!UnitsJoin(text, i, run, right))
                {
                    return i;
                }

                run = run.Advance(left, right);
                left = right;
            }

            return text.Length;
        }

        public static bool IsSafeBreak(ReadOnlySpan<char> text, int index)
        {
            var left = UnicodeSegmentation.PropertiesBefore(text, index, out _).Sentence;
            var right = UnicodeSegmentation.PropertiesAt(text, index, out _).Sentence;
            if (IsParaSep(left))
            {
                return !(left == SentenceProperty.CR && right == SentenceProperty.LF); // SB4
            }

            if (right is not (SentenceProperty.Upper or SentenceProperty.OLetter))
            {
                return false;
            }

            // SB11: SATerm Close* Sp*, then an Upper or OLetter that ends the SB8 lookahead at once. SB7 can
            // join an ATerm directly followed by Upper, so that case needs a Close or Sp between them.
            var position = index;
            var sawSpace = false;
            var sawClose = false;
            while (position > 0)
            {
                var p = UnicodeSegmentation.PropertiesBefore(text, position, out var length).Sentence;
                position -= length;
                if (p is SentenceProperty.Extend or SentenceProperty.Format)
                {
                    continue;
                }

                if (p == SentenceProperty.Sp && !sawClose)
                {
                    sawSpace = true;
                }
                else if (p == SentenceProperty.Close)
                {
                    sawClose = true;
                }
                else
                {
                    return p == SentenceProperty.STerm
                        || (p == SentenceProperty.ATerm && (sawSpace || sawClose || right == SentenceProperty.OLetter));
                }
            }

            return false;
        }

        // SB6 to SB998 between the unit that ends the terminator run and the right unit at index.
        private static bool UnitsJoin(ReadOnlySpan<char> text, int index, TerminatorRun run, SentenceProperty right)
        {
            if (run.Kind == RunKind.Terminator && run.IsATerm)
            {
                if (right == SentenceProperty.Numeric)
                {
                    return true; // SB6
                }

                if (run.AfterLetter && right == SentenceProperty.Upper)
                {
                    return true; // SB7
                }
            }

            if (run.Kind == RunKind.None)
            {
                return true; // SB998
            }

            if (right is SentenceProperty.SContinue or SentenceProperty.ATerm or SentenceProperty.STerm)
            {
                return true; // SB8a
            }

            if (run.Kind != RunKind.Space && (right == SentenceProperty.Close || right == SentenceProperty.Sp || IsParaSep(right)))
            {
                return true; // SB9
            }

            if (right == SentenceProperty.Sp || IsParaSep(right))
            {
                return true; // SB10
            }

            // SB8 is checked last so that its lookahead runs once per terminator run, which keeps a scan linear.
            return run.IsATerm && LowerFollows(text, index); // SB8, else SB11
        }

        // SB8: ( ¬(OLetter | Upper | Lower | ParaSep | SATerm) )* Lower from index on.
        private static bool LowerFollows(ReadOnlySpan<char> text, int index)
        {
            while (index < text.Length)
            {
                var p = UnicodeSegmentation.PropertiesAt(text, index, out var length).Sentence;
                index += length;
                switch (p)
                {
                    case SentenceProperty.Lower:
                        return true;
                    case SentenceProperty.OLetter or SentenceProperty.Upper or SentenceProperty.ATerm or SentenceProperty.STerm:
                        return false;
                }

                if (IsParaSep(p))
                {
                    return false;
                }
            }

            return false;
        }
    }

    private static bool IsParaSep(SentenceProperty p) => p is SentenceProperty.Sep or SentenceProperty.CR or SentenceProperty.LF;

    private enum RunKind : byte
    {
        None = 0,
        Terminator,
        Close,
        Space,
    }

    // How the units scanned so far end: SATerm, SATerm Close+, SATerm Close* Sp+, or none of these.
    // IsATerm and AfterLetter describe the terminator; AfterLetter is true when an Upper or Lower unit
    // comes right before it, for SB7.
    private readonly record struct TerminatorRun(RunKind Kind, bool IsATerm, bool AfterLetter)
    {
        public static TerminatorRun None => default;

        public TerminatorRun Advance(SentenceProperty? left, SentenceProperty right) => right switch
        {
            SentenceProperty.ATerm or SentenceProperty.STerm
                => new TerminatorRun(RunKind.Terminator, right == SentenceProperty.ATerm, left is SentenceProperty.Upper or SentenceProperty.Lower),
            SentenceProperty.Close when Kind is RunKind.Terminator or RunKind.Close => this with { Kind = RunKind.Close },
            SentenceProperty.Sp when Kind != RunKind.None => this with { Kind = RunKind.Space },
            _ => None,
        };
    }
}
