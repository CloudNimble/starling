using System.Text;
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Transforms;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Engine;

/// <summary>
/// Serializes a parsed inline <c>&lt;svg&gt;</c> DOM subtree back into an SVG
/// document string the managed <see cref="Starling.Paint.Svg.SvgImageDecoder"/>
/// can rasterize. The decoder parses with <c>System.Xml.Linq</c> and looks up
/// element/attribute names case-insensitively by local name, so we emit plain
/// (namespace-free) tags and rely on XML escaping for attribute/text values.
/// </summary>
internal static class InlineSvgSerializer
{
    // Every property the decoder reads. The decoder sees neither document
    // style sheets nor var(), so each element carries the computed value in
    // its style attribute, which the decoder applies last.
    private static readonly (PropertyId Id, string Name)[] s_paintProperties =
    [
        (PropertyId.Fill, "fill"),
        (PropertyId.FillOpacity, "fill-opacity"),
        (PropertyId.FillRule, "fill-rule"),
        (PropertyId.Stroke, "stroke"),
        (PropertyId.StrokeWidth, "stroke-width"),
        (PropertyId.StrokeOpacity, "stroke-opacity"),
        (PropertyId.StrokeDasharray, "stroke-dasharray"),
        (PropertyId.StrokeDashoffset, "stroke-dashoffset"),
        (PropertyId.StrokeLinecap, "stroke-linecap"),
        (PropertyId.StrokeLinejoin, "stroke-linejoin"),
        (PropertyId.StrokeMiterlimit, "stroke-miterlimit"),
        (PropertyId.PaintOrder, "paint-order"),
        (PropertyId.MarkerStart, "marker-start"),
        (PropertyId.MarkerMid, "marker-mid"),
        (PropertyId.MarkerEnd, "marker-end"),
        (PropertyId.ClipRule, "clip-rule"),
        (PropertyId.ClipPath, "clip-path"),
        (PropertyId.MaskImage, "mask"),
        (PropertyId.Filter, "filter"),
        (PropertyId.StopColor, "stop-color"),
        (PropertyId.StopOpacity, "stop-opacity"),
        (PropertyId.FloodColor, "flood-color"),
        (PropertyId.FloodOpacity, "flood-opacity"),
        (PropertyId.Opacity, "opacity"),
        (PropertyId.MixBlendMode, "mix-blend-mode"),
        (PropertyId.Visibility, "visibility"),
        (PropertyId.Display, "display"),
        (PropertyId.FontFamily, "font-family"),
        (PropertyId.FontSize, "font-size"),
    ];

    public static string Serialize(Element svg, Func<Element, ComputedStyle> styleOf)
    {
        var sb = new StringBuilder();
        // The decoder starts the root from initial values, not from what the
        // svg inherits, so the root compares against those.
        WriteElement(sb, svg, styleOf, parentStyle: null);
        return sb.ToString();
    }

    private static void WriteElement(StringBuilder sb, Element el, Func<Element, ComputedStyle> styleOf, ComputedStyle? parentStyle)
    {
        var tag = el.LocalName;
        var style = styleOf(el);
        sb.Append('<').Append(tag);

        foreach (var attr in el.Attributes)
        {
            // Skip namespace declarations: the decoder ignores namespaces and a
            // bare `xmlns` round-trips fine, but `xmlns:foo` prefixed attrs add
            // nothing the local-name lookup uses. The style attribute is
            // written below with the computed declarations.
            if (attr.Name.StartsWith("xmlns:", StringComparison.Ordinal) || attr.Name == "style")
            {
                continue;
            }

            sb.Append(' ').Append(attr.Name).Append("=\"");
            AppendEscaped(sb, attr.Value, attribute: true);
            sb.Append('"');
        }

        WriteStyle(sb, el, style, parentStyle);

        if (el.FirstChild is null)
        {
            sb.Append("/>");
            return;
        }

        sb.Append('>');
        for (var child = el.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child)
            {
                // The document cascade already applied it.
                case Element { LocalName: "style" }:
                    break;
                case Element childEl:
                    WriteElement(sb, childEl, styleOf, style);
                    break;
                case Text text:
                    AppendEscaped(sb, text.Data, attribute: false);
                    break;
            }
        }
        sb.Append("</").Append(tag).Append('>');
    }

    /// <summary>
    /// Write the style attribute followed by each computed painting property
    /// the decoder could otherwise get wrong: one the element sets itself, or
    /// one whose value differs from what the decoder inherits or defaults to.
    /// An inherited value stays implicit, so a <c>&lt;use&gt;</c> instance
    /// still passes its own paint to the shapes it references.
    /// </summary>
    private static void WriteStyle(StringBuilder sb, Element el, ComputedStyle style, ComputedStyle? parentStyle)
    {
        var authored = el.GetAttribute("style");
        var start = sb.Length;
        sb.Append(" style=\"");
        AppendEscaped(sb, authored, attribute: true);
        var any = !string.IsNullOrEmpty(authored);
        foreach (var (id, name) in s_paintProperties)
        {
            var value = style.Get(id);
            var unset = PropertyRegistry.Inherits(id) && parentStyle is not null
                ? Equals(value, parentStyle.Get(id))
                : Equals(value, PropertyRegistry.InitialValue(id));
            if (unset && authored is null && !el.HasAttribute(name))
            {
                continue;
            }

            // The decoder hides on display none alone.
            if (id == PropertyId.Display && !IsKeyword(value, "none"))
            {
                continue;
            }

            sb.Append(';').Append(name).Append(':');
            AppendEscaped(sb, ValueText(id, value, style), attribute: true);
            any = true;
        }

        // CSS Transforms 1 §7: the cascade folds the transform attribute in
        // as a presentation attribute, so the computed value, none included,
        // replaces it. The origin and reference box apply to either.
        var transform = style.Get(PropertyId.Transform);
        if (TransformParser.AsList(transform) is not null || el.HasAttribute("transform"))
        {
            AppendDeclaration(sb, "transform", transform);
            AppendDeclaration(sb, "transform-origin", style.Get(PropertyId.TransformOrigin));
            AppendDeclaration(sb, "transform-box", style.Get(PropertyId.TransformBox));
            any = true;
        }

        if (!any)
        {
            sb.Length = start;
            return;
        }

        sb.Append('"');
    }

    private static void AppendDeclaration(StringBuilder sb, string name, CssValue value)
    {
        sb.Append(';').Append(name).Append(':');
        AppendEscaped(sb, ComputedStyle.ToCssText(value), attribute: true);
    }

    // currentColor resolves against the element's own color, which the
    // decoder does not know when a style sheet sets it. The decoder reads an
    // opacity as a number.
    private static string ValueText(PropertyId id, CssValue value, ComputedStyle style)
        => value switch
        {
            CssKeyword { Name: var name } when name.Equals("currentColor", StringComparison.OrdinalIgnoreCase)
                => ComputedStyle.ToCssText(style.GetColor(PropertyId.Color)),
            CssPercentage { Value: var percent } when id is PropertyId.Opacity or PropertyId.FillOpacity
                or PropertyId.StrokeOpacity or PropertyId.StopOpacity or PropertyId.FloodOpacity
                => (percent / 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => ComputedStyle.ToCssText(value),
        };

    private static bool IsKeyword(CssValue value, string name)
        => value is CssKeyword { Name: var keyword } && keyword.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static void AppendEscaped(StringBuilder sb, string? value, bool attribute)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        foreach (var c in value)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"' when attribute: sb.Append("&quot;"); break;
                default: sb.Append(c); break;
            }
        }
    }
}
