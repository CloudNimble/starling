// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Geometry;
using Starling.Dom.Svg;

namespace Starling.Css.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGAnimatedRect">SVG 2 §4.6.8</see>
/// <c>SVGAnimatedRect</c> for <c>viewBox</c>. An absent or invalid attribute
/// reflects as the rectangle 0 0 0 0.
/// </summary>
public sealed class SvgAnimatedRect : SvgReflectedAttribute
{
    internal SvgAnimatedRect(SvgElement element) : base(element, "viewBox")
    {
        BaseVal = new DomRect(0, 0, 0, 0) { Reflection = new RectReflection(this) };
        AnimVal = new DomRectReadOnly(0, 0, 0, 0);
        Observe();
    }

    public DomRect BaseVal { get; }

    public DomRectReadOnly AnimVal { get; }

    public override void Reserialize()
    {
        AnimVal.Assign(BaseVal.X, BaseVal.Y, BaseVal.Width, BaseVal.Height);
        Write(string.Join(' ', N(BaseVal.X), N(BaseVal.Y), N(BaseVal.Width), N(BaseVal.Height)));
    }

    protected override void Synchronize(string? text)
    {
        var (x, y, width, height) = SvgValueParser.ParseNumberList(text) is [var a, var b, var c, var d] && c >= 0 && d >= 0
            ? (a, b, c, d)
            : (0f, 0f, 0f, 0f);
        BaseVal.Assign(x, y, width, height);
        AnimVal.Assign(x, y, width, height);
    }

    private static string N(double value) => SvgValueParser.FormatNumber((float)value);

    private sealed class RectReflection(SvgAnimatedRect owner) : GeometryReflection
    {
        internal override void CheckWritable()
        {
        }

        internal override void Changed() => owner.Reserialize();
    }
}
