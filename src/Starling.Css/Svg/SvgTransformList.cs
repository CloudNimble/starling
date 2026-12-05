// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Dom.Svg;

namespace Starling.Css.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/coords.html#InterfaceSVGTransformList">SVG 2 §8.14.3</see>
/// <c>SVGTransformList</c>, reflecting <c>transform</c>, <c>gradientTransform</c>
/// or <c>patternTransform</c>.
/// </summary>
public sealed class SvgTransformList : SvgList<SvgTransform, SvgTransformValue>
{
    internal SvgTransformList(SvgElement element, string name, bool readOnly) : base(element, name, readOnly) => Observe();

    /// <summary>A new detached matrix transform with the 2D components of
    /// <paramref name="matrix"/>.</summary>
    public static SvgTransform CreateSVGTransformFromMatrix(AbstractMatrix matrix)
    {
        var transform = new SvgTransform();
        transform.SetMatrix(matrix);
        return transform;
    }

    /// <summary>Replaces the items with one matrix transform, their product,
    /// and returns it; null for an empty list.</summary>
    public SvgTransform? Consolidate()
    {
        if (IsReadOnly)
        {
            throw Dom.DomException.Create("NoModificationAllowedError", "The list is read only.");
        }

        if (Length == 0)
        {
            return null;
        }

        double a = 1, b = 0, c = 0, d = 1, e = 0, f = 0;
        foreach (var item in Items)
        {
            var m = item.Current;
            (a, b, c, d, e, f) = (
                (a * m.A) + (c * m.B), (b * m.A) + (d * m.B),
                (a * m.C) + (c * m.D), (b * m.C) + (d * m.D),
                (a * m.E) + (c * m.F) + e, (b * m.E) + (d * m.F) + f);
        }

        return Initialize(new SvgTransform(SvgTransformValue.Matrix(a, b, c, d, e, f)));
    }

    /// <summary>The functions of an SVG 1.1 transform list, or null when the
    /// text is not one. Absent text is the empty list.</summary>
    public static List<SvgTransformValue>? ParseTransformList(string? text)
    {
        var result = new List<SvgTransformValue>();
        if (text is null)
        {
            return result;
        }

        var span = text.AsSpan();
        Span<double> numbers = stackalloc double[6];
        int i = SvgValueParser.SkipWhitespace(span, 0);
        while (i < span.Length)
        {
            int nameEnd = i;
            while (nameEnd < span.Length && char.IsAsciiLetter(span[nameEnd]))
            {
                nameEnd++;
            }

            var name = span[i..nameEnd];
            i = SvgValueParser.SkipWhitespace(span, nameEnd);
            if (i == span.Length || span[i] != '(')
            {
                return null;
            }

            i = SvgValueParser.SkipWhitespace(span, i + 1);
            int count = 0;
            while (i < span.Length && span[i] != ')')
            {
                if (count == numbers.Length || !SvgValueParser.TryReadNumber(span, ref i, out numbers[count]))
                {
                    return null;
                }

                count++;
                i = SvgValueParser.SkipWhitespace(span, i);
                if (i < span.Length && span[i] == ',')
                {
                    i = SvgValueParser.SkipWhitespace(span, i + 1);
                    if (i < span.Length && span[i] == ')')
                    {
                        return null;
                    }
                }
            }

            if (i == span.Length || Create(name, numbers[..count]) is not { } transform)
            {
                return null;
            }

            result.Add(transform);
            i = SkipCommaWhitespace(span, i + 1);
        }

        return result;
    }

    protected override List<SvgTransformValue>? Parse(string? text) => ParseTransformList(text);

    protected override SvgTransform CreateItem(SvgTransformValue value)
    {
        var item = new SvgTransform(value);
        item.Attach(this, IsReadOnly);
        return item;
    }

    protected override void SetValue(SvgTransform item, SvgTransformValue value) => item.Current = value;

    protected override bool IsDetached(SvgTransform item) => item.IsDetached;

    protected override SvgTransform Copy(SvgTransform item) => item.Copy();

    protected override void Attach(SvgTransform item) => item.Attach(this, IsReadOnly);

    protected override void Detach(SvgTransform item) => item.Detach();

    protected override string Serialize(SvgTransform item) => item.Current.Serialize();

    private static SvgTransformValue? Create(ReadOnlySpan<char> name, ReadOnlySpan<double> n) => name switch
    {
        "matrix" when n.Length == 6 => SvgTransformValue.Matrix(n[0], n[1], n[2], n[3], n[4], n[5]),
        "translate" when n.Length is 1 or 2 => SvgTransformValue.Translate(n[0], n.Length == 2 ? n[1] : 0),
        "scale" when n.Length is 1 or 2 => SvgTransformValue.Scale(n[0], n.Length == 2 ? n[1] : n[0]),
        "rotate" when n.Length is 1 or 3 => SvgTransformValue.Rotate(n[0], n.Length == 3 ? n[1] : 0, n.Length == 3 ? n[2] : 0),
        "skewX" when n.Length == 1 => SvgTransformValue.SkewX(n[0]),
        "skewY" when n.Length == 1 => SvgTransformValue.SkewY(n[0]),
        _ => null,
    };

    // SVG 1.1 separates transforms by comma-wsp+, and browsers also accept none.
    private static int SkipCommaWhitespace(ReadOnlySpan<char> span, int i)
    {
        while (i < span.Length && (span[i] == ',' || span[i] is ' ' or '\t' or '\n' or '\r' or '\f'))
        {
            i++;
        }

        return i;
    }
}

/// <summary><c>SVGAnimatedTransformList</c>.</summary>
public sealed class SvgAnimatedTransformList
{
    internal SvgAnimatedTransformList(SvgElement element, string name)
    {
        BaseVal = new SvgTransformList(element, name, readOnly: false);
        AnimVal = new SvgTransformList(element, name, readOnly: true);
    }

    public SvgTransformList BaseVal { get; }

    public SvgTransformList AnimVal { get; }
}
