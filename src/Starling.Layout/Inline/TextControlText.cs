// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Text;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Layout.Box;

namespace Starling.Layout.Inline;

// The value of a <textarea> laid out as a block of text. Each line between line feeds is a
// paragraph laid out by the inline formatting context on its own and cached per control, so an
// edit re-shapes only the paragraphs it changed.
internal sealed partial class InlineLayout
{
    private static readonly ConditionalWeakTable<Element, ParagraphCache> ParagraphCaches = [];

    // The properties a paragraph's line boxes depend on, besides its text and the width.
    private static readonly PropertyId[] ParagraphProperties =
    [
        PropertyId.FontFamily, PropertyId.FontSize, PropertyId.FontWeight, PropertyId.FontStyle, PropertyId.FontStretch,
        PropertyId.FontVariationSettings, PropertyId.FontOpticalSizing, PropertyId.LineHeight, PropertyId.LetterSpacing,
        PropertyId.WordSpacing, PropertyId.TabSize, PropertyId.WhiteSpace, PropertyId.WhiteSpaceCollapse, PropertyId.TextWrap,
        PropertyId.OverflowWrap, PropertyId.WordBreak, PropertyId.TextTransform, PropertyId.TextIndent, PropertyId.TextAlign,
        PropertyId.TextOverflow, PropertyId.LineClamp,
    ];

    private static readonly Dictionary<PropertyId, CssValue> NoTextIndent = new() { [PropertyId.TextIndent] = new CssLength(0, CssLengthUnit.Px) };

    internal static bool IsTextarea(Element? element) => element is { Namespace: Element.HtmlNamespace, LocalName: "textarea" };

    /// <summary>[Spec] HTML §15.5.16: the textarea effective width, <c>cols</c> (default 20)
    /// average character widths. Scrollbars overlay the content, so they add nothing.</summary>
    internal double TextareaContentWidth(Box.Box textarea)
    {
        var cols = ReflectedAttributes.GetUnsignedLong(textarea.Element!, "cols", 20);
        if (cols <= 0)
        {
            cols = 20;
        }

        var fontSize = ResolveFontSize(textarea.Style);
        var spec = ResolveFontSpec(textarea.Style);
        double average;
        if (_measurer.CharWidths(fontSize, spec) is { } widths)
        {
            average = Math.Max(widths.Average, Math.Round(widths.Average, MidpointRounding.AwayFromZero));
        }
        else
        {
            var zero = _measurer.MeasureWidth("0", fontSize, spec);
            average = zero > 0 ? zero : fontSize * 0.5;
        }

        return cols * average;
    }

    /// <summary>[Spec] HTML §15.5.16: the textarea effective height, <c>rows</c> (default 2) times
    /// the line height.</summary>
    internal double TextareaContentHeight(Box.Box textarea)
    {
        var rows = ReflectedAttributes.GetUnsignedLong(textarea.Element!, "rows", 2);
        if (rows <= 0)
        {
            rows = 2;
        }

        var fontSize = ResolveFontSize(textarea.Style);
        return rows * ResolveLineHeight(textarea.Style, fontSize, ResolveFontSpec(textarea.Style));
    }

    /// <summary>Lays out a block-level textarea <paramref name="contentWidth"/> wide. Sets its
    /// intrinsic width and returns the content height its <c>rows</c> ask for; the value
    /// overflows into the scroll container below that.</summary>
    internal double LayoutBlockTextarea(Box.Box textarea, double contentWidth)
    {
        textarea.TextControlWidth = TextareaContentWidth(textarea);
        LayoutTextareaValue(textarea, contentWidth);
        return TextareaContentHeight(textarea);
    }

    /// <summary>Lays the value or placeholder of <paramref name="textarea"/> out in lines
    /// <paramref name="contentWidth"/> wide from the top of its content box, and records them in
    /// <see cref="Box.Box.TextControl"/>.</summary>
    internal void LayoutTextareaValue(Box.Box textarea, double contentWidth)
    {
        if (FindRun(textarea) is not { } run)
        {
            textarea.TextControl = null;
            return;
        }

        if (!ReferenceEquals(run.Parent, textarea) && run.Parent is { } wrapper)
        {
            wrapper.Frame = new Rect(0, 0, contentWidth, 0);
        }

        var containerStyle = textarea.Style;
        var textStyle = run.Style ?? containerStyle;
        var cache = ParagraphCaches.GetOrCreateValue(textarea.Element!);
        cache.Begin(_measurer.FontEnvironment, ParagraphKey(containerStyle, textStyle, contentWidth, run.IsPlaceholder));

        var text = run.Text;
        var ws = WhiteSpaceMode.Resolve(textStyle);
        var fontSize = ResolveFontSize(textStyle);
        var spec = ResolveFontSpec(textStyle);
        var lineHeight = ResolveLineHeight(textStyle, fontSize, spec);
        var baseline = _measurer.Baseline(fontSize, spec) + HalfLeading(lineHeight, fontSize, spec);
        var emptyLineX = EmptyLineX(containerStyle, fontSize, contentWidth);
        ComputedStyle? laterStyle = null;

        run.Fragments.Clear();
        var lines = new List<TextControlLine>();
        var starts = new List<int>();
        var ends = new List<int>();
        var top = 0d;
        var paragraphStart = 0;
        while (true)
        {
            var paragraphEnd = ws.PreserveNewlines ? text.IndexOf('\n', paragraphStart) : -1;
            if (paragraphEnd < 0)
            {
                paragraphEnd = text.Length;
            }

            var paragraph = text[paragraphStart..paragraphEnd];
            var first = paragraphStart == 0;
            var lines0 = cache.Get(paragraph, first);
            if (lines0 is null)
            {
                var style = first ? containerStyle : laterStyle ??= containerStyle?.WithOverrides(NoTextIndent);
                lines0 = paragraph.Length == 0
                    ? EmptyParagraph(first ? emptyLineX : EmptyLineX(laterStyle, fontSize, contentWidth), lineHeight, baseline)
                    : LayoutParagraph(paragraph, style, textStyle, contentWidth, ws.CollapseSpaces);
                cache.Put(paragraph, first, lines0);
            }

            foreach (var fragment in lines0.Fragments)
            {
                run.Fragments.Add(fragment with { Y = fragment.Y + top });
            }

            for (var i = 0; i < lines0.FragmentStarts.Length; i++)
            {
                starts.Add(paragraphStart + lines0.FragmentStarts[i]);
                ends.Add(paragraphStart + lines0.FragmentEnds[i]);
            }

            foreach (var line in lines0.Lines)
            {
                lines.Add(new TextControlLine(paragraphStart + line.Start, paragraphStart + line.End, top + line.Top, line.Height, line.Stops));
            }

            top += lines0.Height;
            if (paragraphEnd == text.Length)
            {
                break;
            }

            paragraphStart = paragraphEnd + 1;
        }

        cache.End();
        var valueLines = run.IsPlaceholder
            ? new TextControlLines([new TextControlLine(0, 0, 0, lineHeight, [(float)emptyLineX])])
            : new TextControlLines([.. lines]);
        textarea.TextControl = new TextControlLayout(run, valueLines, [.. starts], [.. ends], run.IsPlaceholder);
    }

    private static TextBox? FindRun(Box.Box box)
    {
        foreach (var child in box.Children)
        {
            if (child is TextBox text)
            {
                return text;
            }

            if (child.Kind == BoxKind.AnonymousBlock && FindRun(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static string ParagraphKey(ComputedStyle? containerStyle, ComputedStyle? textStyle, double width, bool placeholder)
    {
        var key = new StringBuilder();
        key.Append(width.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(placeholder ? "|p" : "|v");
        foreach (var style in (ReadOnlySpan<ComputedStyle?>)[containerStyle, textStyle])
        {
            foreach (var property in ParagraphProperties)
            {
                key.Append('|');
                if (style?.Get(property) is { } value)
                {
                    key.Append(ComputedStyle.ToCssText(value));
                }
            }
        }

        return key.ToString();
    }

    // The caret of an empty line sits at the start edge, or where text-align puts a line's content.
    private double EmptyLineX(ComputedStyle? style, double fontSize, double width)
    {
        var align = (style?.Get(PropertyId.TextAlign) as CssKeyword)?.Name;
        return align switch
        {
            "center" or "-webkit-center" => width / 2,
            "right" or "end" or "-webkit-right" => width,
            _ => Math.Max(0, ResolveTextIndent(style, fontSize, width)),
        };
    }

    private static ParagraphLines EmptyParagraph(double x, double lineHeight, double baseline)
        => new(lineHeight,
            [new TextFragment(string.Empty, x, 0, 0, lineHeight, baseline)],
            [0],
            [0],
            [new ParagraphLine(0, 0, 0, lineHeight, [(float)x])]);

    private ParagraphLines LayoutParagraph(string paragraph, ComputedStyle? containerStyle, ComputedStyle? textStyle, double width, bool collapse)
    {
        var container = new BlockBox(containerStyle, element: null);
        var run = new TextBox(paragraph, textStyle);
        container.AppendChild(run);
        var height = LayoutLines(container, width, measure: false, floats: null);
        _tokens.Remove(run);

        var fragments = run.Fragments.ToArray();
        var rendered = TextTransformer.Apply(paragraph, TextTransformer.Resolve(textStyle));
        var (starts, ends) = AlignFragments(rendered, fragments, collapse);
        if (rendered.Length != paragraph.Length)
        {
            ScaleOffsets(starts, rendered.Length, paragraph.Length);
            ScaleOffsets(ends, rendered.Length, paragraph.Length);
        }

        var lines = new List<ParagraphLine>();
        var lineFirst = 0;
        for (var i = 1; i <= fragments.Length; i++)
        {
            if (i < fragments.Length && fragments[i].Y == fragments[lineFirst].Y)
            {
                continue;
            }

            var start = lines.Count == 0 ? 0 : starts[lineFirst];
            var end = i == fragments.Length ? paragraph.Length : starts[i];
            lines.Add(new ParagraphLine(start, end, fragments[lineFirst].Y, fragments[lineFirst].Height,
                Stops(paragraph, fragments, starts, ends, lineFirst, i, start, end)));
            lineFirst = i;
        }

        return new ParagraphLines(height, fragments, starts, ends, [.. lines]);
    }

    // The value offsets each fragment covers. The fragments follow the text in order; collapsed
    // white space either leads a line and was dropped, or became one space fragment.
    private static (int[] Starts, int[] Ends) AlignFragments(string text, TextFragment[] fragments, bool collapse)
    {
        var starts = new int[fragments.Length];
        var ends = new int[fragments.Length];
        var cursor = 0;
        for (var i = 0; i < fragments.Length; i++)
        {
            var fragment = fragments[i].Text;
            if (collapse && fragment == " ")
            {
                starts[i] = cursor;
                cursor++;
                while (cursor < text.Length && IsCollapsible(text[cursor]))
                {
                    cursor++;
                }
            }
            else
            {
                while (collapse && cursor < text.Length && IsCollapsible(text[cursor]))
                {
                    cursor++;
                }

                starts[i] = cursor;
                cursor = Math.Min(cursor + fragment.Length, text.Length);
            }

            cursor = Math.Min(cursor, text.Length);
            ends[i] = cursor;
        }

        return (starts, ends);

        static bool IsCollapsible(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';
    }

    private static void ScaleOffsets(int[] offsets, int from, int to)
    {
        for (var i = 0; i < offsets.Length; i++)
        {
            offsets[i] = (int)Math.Round(offsets[i] * (double)to / from);
        }
    }

    // The caret's left edge before each offset of the line [start, end].
    private static float[] Stops(string text, TextFragment[] fragments, int[] starts, int[] ends, int first, int last, int start, int end)
    {
        var stops = new float[end - start + 1];
        var x = fragments[first].X;
        var next = start;
        for (var i = first; i < last; i++)
        {
            var fragment = fragments[i];
            for (; next < starts[i] && next <= end; next++)
            {
                stops[next - start] = (float)x;
            }

            var span = ends[i] - starts[i];
            for (; next < ends[i] && next <= end; next++)
            {
                var index = next - starts[i];
                var charIndex = span == fragment.Text.Length ? index : index == 0 ? 0 : fragment.Text.Length;
                stops[next - start] = next > 0 && next < text.Length && char.IsLowSurrogate(text[next]) && char.IsHighSurrogate(text[next - 1])
                    ? float.NaN
                    : (float)(fragment.X + PenX(fragment, charIndex));
            }

            x = fragment.X + fragment.Width;
        }

        for (; next <= end; next++)
        {
            stops[next - start] = (float)x;
        }

        return stops;
    }

    // The pen offset before code unit index within a fragment. Letter- and word-spacing widen
    // the fragment past its shaped advance, spread evenly over its code units.
    private static double PenX(TextFragment fragment, int index)
    {
        var length = fragment.Text.Length;
        if (length == 0 || index <= 0)
        {
            return 0;
        }

        if (index >= length)
        {
            return fragment.Width;
        }

        if (fragment.Shaped is { } shaped && shaped.Glyphs.Length == length)
        {
            return shaped.Glyphs[index].X + (index * (fragment.Width - shaped.Advance) / length);
        }

        return fragment.Width * index / length;
    }

    /// <summary>One visual line of a paragraph, offsets and top relative to the paragraph.</summary>
    private sealed record ParagraphLine(int Start, int End, double Top, double Height, float[] Stops);

    /// <summary>A paragraph's laid-out fragments, the offsets each covers, and its lines.</summary>
    private sealed record ParagraphLines(double Height, TextFragment[] Fragments, int[] FragmentStarts, int[] FragmentEnds, ParagraphLine[] Lines);

    /// <summary>The paragraphs of one control laid out at one width and style. Each layout keeps
    /// the paragraphs it used and drops the rest.</summary>
    private sealed class ParagraphCache
    {
        private object? _environment;
        private string? _key;
        private Dictionary<string, ParagraphLines> _current = new(StringComparer.Ordinal);
        private Dictionary<string, ParagraphLines> _next = new(StringComparer.Ordinal);
        private (string Text, ParagraphLines Lines)? _first;
        private (string Text, ParagraphLines Lines)? _nextFirst;

        public void Begin(object environment, string key)
        {
            if (!Equals(_environment, environment) || !string.Equals(_key, key, StringComparison.Ordinal))
            {
                _environment = environment;
                _key = key;
                _current.Clear();
                _first = null;
            }

            _next.Clear();
            _nextFirst = null;
        }

        // The first paragraph takes text-indent, so it is kept apart from the others.
        public ParagraphLines? Get(string text, bool first)
        {
            if (first)
            {
                return _first is { } kept && string.Equals(kept.Text, text, StringComparison.Ordinal) ? kept.Lines : null;
            }

            if (_current.TryGetValue(text, out var lines))
            {
                _next.TryAdd(text, lines);
                return lines;
            }

            return null;
        }

        public void Put(string text, bool first, ParagraphLines lines)
        {
            if (first)
            {
                _nextFirst = (text, lines);
            }
            else
            {
                _next.TryAdd(text, lines);
            }
        }

        public void End()
        {
            _nextFirst ??= _first;
            (_current, _next) = (_next, _current);
            _next.Clear();
            _first = _nextFirst;
        }
    }
}
