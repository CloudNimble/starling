// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Dom;
using Starling.Dom.Svg;

namespace Starling.Css.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/shapes.html#InterfaceSVGPointList">SVG 2 §10.10.1</see>
/// <c>SVGPointList</c>: the <c>points</c> of a polyline or polygon. The items
/// are <c>DOMPoint</c> objects; changing one reserializes the attribute.
/// </summary>
public sealed class SvgPointList : SvgList<DomPoint, (double X, double Y)>
{
    internal SvgPointList(SvgElement element, bool readOnly) : base(element, "points", readOnly) => Observe();

    /// <summary>The coordinate pairs of <c>points</c> text. SVG 2 §10.10
    /// renders a polyline in error up to the error, so the pairs before the
    /// first invalid number, or an odd last number, are kept.</summary>
    public static List<(double X, double Y)> ParsePoints(string? text)
    {
        var result = new List<(double X, double Y)>();
        if (text is null)
        {
            return result;
        }

        var span = text.AsSpan();
        int i = SvgValueParser.SkipWhitespace(span, 0);
        double? pending = null;
        while (i < span.Length && SvgValueParser.TryReadNumber(span, ref i, out double number))
        {
            if (pending is { } x)
            {
                result.Add((x, number));
                pending = null;
            }
            else
            {
                pending = number;
            }

            if (!SvgValueParser.TrySkipSeparator(span, ref i))
            {
                break;
            }
        }

        return result;
    }

    protected override List<(double X, double Y)>? Parse(string? text) => ParsePoints(text);

    protected override DomPoint CreateItem((double X, double Y) value) =>
        new(value.X, value.Y, 0, 1) { Reflection = new PointReflection(this) };

    protected override void SetValue(DomPoint item, (double X, double Y) value) => item.Assign(value.X, value.Y);

    protected override bool IsDetached(DomPoint item) => item.Reflection is null;

    protected override DomPoint Copy(DomPoint item) => new(item.X, item.Y, item.Z, item.W);

    protected override void Attach(DomPoint item) => item.Reflection = new PointReflection(this);

    protected override void Detach(DomPoint item) => item.Reflection = null;

    protected override string Serialize(DomPoint item) =>
        SvgValueParser.FormatNumber((float)item.X) + "," + SvgValueParser.FormatNumber((float)item.Y);

    private sealed class PointReflection(SvgPointList list) : GeometryReflection
    {
        internal override void CheckWritable()
        {
            if (list.IsReadOnly)
            {
                throw DomException.Create("NoModificationAllowedError", "The point is read only.");
            }
        }

        internal override void Changed() => list.Reserialize();
    }
}
