// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>Reads inline formats from elements and inline styles, as the execCommand draft's
/// "effective command value" does for bold, italic and underline without computed style.</summary>
internal static class InlineFormats
{
    /// <summary>The element <c>execCommand</c> wraps text in when <c>styleWithCSS</c> is false.</summary>
    public static string TagName(InlineFormat format) => format switch
    {
        InlineFormat.Bold => "b",
        InlineFormat.Italic => "i",
        _ => "u",
    };

    /// <summary>True when <paramref name="text"/> or an ancestor up to the host has the format.</summary>
    public static bool Has(Text text, InlineFormat format, Element host) =>
        text.ParentElement is { } parent && HasElement(parent, format, host);

    /// <summary>True when <paramref name="element"/> or an ancestor up to the host has the format.</summary>
    public static bool HasElement(Element element, InlineFormat format, Element host)
    {
        for (var current = element; current is not null; current = current.ParentElement)
        {
            if (IsFormatting(current, format) || HasStyle(current, format))
            {
                return true;
            }

            if (ReferenceEquals(current, host))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The nearest formatting element of <paramref name="format"/> around the node, up to
    /// the host, or null.</summary>
    public static Element? FormattingAncestor(Node node, InlineFormat format, Element host)
    {
        for (var current = node.ParentElement; current is not null && !ReferenceEquals(current, host); current = current.ParentElement)
        {
            if (IsFormatting(current, format))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsFormatting(Element element, InlineFormat format) =>
        element.Namespace == Element.HtmlNamespace && format switch
        {
            InlineFormat.Bold => element.LocalName is "b" or "strong",
            InlineFormat.Italic => element.LocalName is "i" or "em",
            _ => element.LocalName == "u",
        };

    private static bool HasStyle(Element element, InlineFormat format)
    {
        if (element.GetAttribute("style") is not { } style)
        {
            return false;
        }

        return format switch
        {
            InlineFormat.Bold => Declares(style, "font-weight", "bold") || Declares(style, "font-weight", "700")
                || Declares(style, "font-weight", "800") || Declares(style, "font-weight", "900") || Declares(style, "font-weight", "600"),
            InlineFormat.Italic => Declares(style, "font-style", "italic") || Declares(style, "font-style", "oblique"),
            _ => Declares(style, "text-decoration", "underline"),
        };
    }

    private static bool Declares(string style, string property, string value)
    {
        foreach (var range in style.AsSpan().Split(';'))
        {
            var declaration = style.AsSpan(range.Start.Value, range.End.Value - range.Start.Value);
            var colon = declaration.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var name = declaration[..colon].Trim();
            if (name.StartsWith(property, StringComparison.OrdinalIgnoreCase)
                && declaration[(colon + 1)..].Contains(value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
