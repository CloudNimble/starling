// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Svg;

/// <summary>
/// The SVG viewport size that percentage lengths of an element resolve
/// against (SVG 2 §8.9), where the document alone decides it.
/// </summary>
public static class SvgViewport
{
    /// <summary>The user-space size of the viewport of the nearest ancestor
    /// <c>svg</c> element: its <c>viewBox</c> size, or its <c>width</c> and
    /// <c>height</c> in absolute units. Null when that needs layout, such as
    /// for an outermost <c>svg</c> sized by CSS or a percentage.</summary>
    public static (double Width, double Height)? Size(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        for (var node = element.ParentNode; node is not null; node = node.ParentNode)
        {
            if (node is not SvgSvgElement svg)
            {
                continue;
            }

            if (ViewBox(svg.GetAttributeNS(null, "viewBox")) is { } box)
            {
                return (box.Width, box.Height);
            }

            return Absolute(svg.GetAttributeNS(null, "width")) is { } width && Absolute(svg.GetAttributeNS(null, "height")) is { } height
                ? (width, height)
                : null;
        }

        return null;
    }

    /// <summary>The <c>viewBox</c> rectangle, or null when the text is absent
    /// or invalid, or the width or height is not positive.</summary>
    public static (double X, double Y, double Width, double Height)? ViewBox(string? text)
    {
        if (text is null || SvgValueParser.ParseNumberList(text) is not [var x, var y, var width, var height] || width <= 0 || height <= 0)
        {
            return null;
        }

        return (x, y, width, height);
    }

    private static double? Absolute(string? text) =>
        SvgValueParser.TryParseLength(text, out var length) && SvgLengthValue.AbsoluteScale(length.Unit) is { } scale
            ? length.Number * scale
            : null;
}
