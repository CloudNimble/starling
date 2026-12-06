// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;

namespace Starling.Dom.Editing;

/// <summary>Element classes that editing reads from element names, following the HTML
/// rendering section's default styles, since the DOM has no computed style.</summary>
internal static class EditingElements
{
    private static readonly FrozenSet<string> Blocks = FrozenSet.Create(StringComparer.Ordinal,
        "address", "article", "aside", "blockquote", "body", "caption", "center", "dd", "details", "dialog", "dir",
        "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6",
        "header", "hgroup", "hr", "html", "legend", "li", "listing", "main", "menu", "nav", "ol", "p", "plaintext",
        "pre", "search", "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul", "xmp");

    private static readonly FrozenSet<string> Atomics = FrozenSet.Create(StringComparer.Ordinal,
        "audio", "button", "canvas", "embed", "hr", "iframe", "img", "input", "meter", "object", "progress",
        "select", "textarea", "video");

    private static readonly FrozenSet<string> Unrendered = FrozenSet.Create(StringComparer.Ordinal,
        "area", "base", "datalist", "head", "link", "meta", "noscript", "param", "rp", "script", "source", "style",
        "template", "title", "track");

    private static readonly FrozenSet<string> Preserving = FrozenSet.Create(StringComparer.Ordinal,
        "listing", "plaintext", "pre", "textarea", "xmp");

    /// <summary>True for an element whose default display is block-level, or a table part.</summary>
    public static bool IsBlock(Element element) =>
        element.Namespace == Element.HtmlNamespace && Blocks.Contains(element.LocalName);

    /// <summary>True for a replaced element, form control or other element the caret does not enter.</summary>
    public static bool IsAtomic(Element element) => element.Namespace switch
    {
        Element.HtmlNamespace => Atomics.Contains(element.LocalName),
        _ => element.LocalName is "svg" or "math",
    };

    /// <summary>False for an element that generates no box: metadata, scripts, templates and
    /// elements with the <c>hidden</c> attribute.</summary>
    public static bool IsRendered(Element element) =>
        !(element.Namespace == Element.HtmlNamespace && (Unrendered.Contains(element.LocalName) || element.HasAttribute("hidden")));

    /// <summary>True when the element preserves white space: a <c>pre</c>-like element, a
    /// plaintext-only editing host, or an inline <c>white-space</c> declaration that preserves it.</summary>
    public static bool PreservesWhiteSpace(Element element)
    {
        if (element.Namespace != Element.HtmlNamespace)
        {
            return false;
        }

        if (Preserving.Contains(element.LocalName) || HtmlElementAttributes.ContentEditable(element) == "plaintext-only")
        {
            return true;
        }

        return element.GetAttribute("style") is { } style
            && style.Contains("white-space", StringComparison.OrdinalIgnoreCase)
            && (style.Contains("pre", StringComparison.OrdinalIgnoreCase) || style.Contains("break-spaces", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for a heading element.</summary>
    public static bool IsHeading(Element element) =>
        element.Namespace == Element.HtmlNamespace && element.LocalName is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
}
