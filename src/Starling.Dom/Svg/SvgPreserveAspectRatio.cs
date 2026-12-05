// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/coords.html#InterfaceSVGPreserveAspectRatio">SVG 2 §8.14.4</see>
/// <c>SVGPreserveAspectRatio</c>: always reflects the <c>preserveAspectRatio</c>
/// attribute of its element.
/// </summary>
public sealed class SvgPreserveAspectRatio
{
    // The alignment keywords in the order of the IDL constants 1 to 10.
    private static readonly string[] Alignments =
    [
        "none", "xMinYMin", "xMidYMin", "xMaxYMin", "xMinYMid", "xMidYMid", "xMaxYMid", "xMinYMax", "xMidYMax", "xMaxYMax",
    ];

    private static readonly string[] MeetOrSliceKeywords = ["meet", "slice"];

    private const int XMidYMid = 6;
    private const int Meet = 1;

    private readonly SvgElement _element;
    private readonly bool _readOnly;

    internal SvgPreserveAspectRatio(SvgElement element, bool readOnly)
    {
        _element = element;
        _readOnly = readOnly;
    }

    public int Align
    {
        get => Parse(_element.GetAttributeNS(null, "preserveAspectRatio")).Align;
        set
        {
            ThrowIfReadOnly();
            if (value < 1 || value > Alignments.Length)
            {
                throw new WebIdlTypeError($"{value} is not an alignment type.");
            }

            Write(value, MeetOrSlice);
        }
    }

    public int MeetOrSlice
    {
        get => Parse(_element.GetAttributeNS(null, "preserveAspectRatio")).MeetOrSlice;
        set
        {
            ThrowIfReadOnly();
            if (value < 1 || value > MeetOrSliceKeywords.Length)
            {
                throw new WebIdlTypeError($"{value} is not a meet-or-slice type.");
            }

            Write(Align, value);
        }
    }

    private void Write(int align, int meetOrSlice) =>
        _element.SetAttributeNS(null, "preserveAspectRatio", Alignments[align - 1] + " " + MeetOrSliceKeywords[meetOrSlice - 1]);

    private void ThrowIfReadOnly()
    {
        if (_readOnly)
        {
            throw DomException.Create("NoModificationAllowedError", "The value is read only.");
        }
    }

    /// <summary>The alignment and meet-or-slice constants of the attribute
    /// text: <c>&lt;align&gt; [ meet | slice ]?</c>. The initial value
    /// <c>xMidYMid meet</c> stands for absent or invalid text.</summary>
    internal static (int Align, int MeetOrSlice) Parse(string? text)
    {
        if (text is null)
        {
            return (XMidYMid, Meet);
        }

        var span = text.AsSpan();
        int i = SvgValueParser.SkipWhitespace(span, 0);
        int align = ReadKeyword(span, ref i, Alignments);
        if (align == 0)
        {
            return (XMidYMid, Meet);
        }

        int afterAlign = i;
        i = SvgValueParser.SkipWhitespace(span, i);
        int meetOrSlice = Meet;
        if (i < span.Length)
        {
            meetOrSlice = i > afterAlign ? ReadKeyword(span, ref i, MeetOrSliceKeywords) : 0;
            if (meetOrSlice == 0 || SvgValueParser.SkipWhitespace(span, i) != span.Length)
            {
                return (XMidYMid, Meet);
            }
        }

        return (align, meetOrSlice);
    }

    // The 1-based index of the keyword at i, or 0.
    private static int ReadKeyword(ReadOnlySpan<char> span, ref int i, string[] keywords)
    {
        int end = i;
        while (end < span.Length && char.IsAsciiLetter(span[end]))
        {
            end++;
        }

        var word = span[i..end];
        for (int k = 0; k < keywords.Length; k++)
        {
            if (word.SequenceEqual(keywords[k]))
            {
                i = end;
                return k + 1;
            }
        }

        return 0;
    }
}

/// <summary><c>SVGAnimatedPreserveAspectRatio</c>.</summary>
public sealed class SvgAnimatedPreserveAspectRatio
{
    internal SvgAnimatedPreserveAspectRatio(SvgElement element)
    {
        BaseVal = new SvgPreserveAspectRatio(element, readOnly: false);
        AnimVal = new SvgPreserveAspectRatio(element, readOnly: true);
    }

    public SvgPreserveAspectRatio BaseVal { get; }

    public SvgPreserveAspectRatio AnimVal { get; }
}
