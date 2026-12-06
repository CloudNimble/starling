// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Html.TreeBuilder;

namespace Starling.Html;

/// <summary>
/// Default <see cref="IHtmlParserBackend"/>: the Starling tree builder. A thin
/// wrapper over <see cref="HtmlTreeBuilder"/> so the seam adds no behavior of its
/// own.
/// </summary>
public sealed class StarlingHtmlBackend : IHtmlParserBackend
{
    /// <inheritdoc/>
    public string Name => "starling";

    /// <inheritdoc/>
    public Document Parse(string html, bool scriptingEnabled)
        => HtmlTreeBuilder.Parse(html, scriptingEnabled, allowDeclarativeShadowRoots: false);

    /// <inheritdoc/>
    public DocumentFragment ParseFragment(string markup, Element context, Document ownerDocument)
        => HtmlTreeBuilder.ParseFragment(markup, context, ownerDocument, scriptingEnabled: false, allowDeclarativeShadowRoots: false);

    /// <inheritdoc/>
    public Document ParseWithDeclarativeShadowRoots(string html, bool scriptingEnabled)
        => HtmlTreeBuilder.Parse(html, scriptingEnabled, allowDeclarativeShadowRoots: true);

    /// <inheritdoc/>
    public Document ParseIframeSrcdoc(string html, bool scriptingEnabled)
        => HtmlTreeBuilder.ParseIframeSrcdoc(html, scriptingEnabled);

    /// <inheritdoc/>
    public DocumentFragment ParseFragmentWithDeclarativeShadowRoots(string markup, Element context, Document ownerDocument)
        => HtmlTreeBuilder.ParseFragment(markup, context, ownerDocument, scriptingEnabled: false, allowDeclarativeShadowRoots: true);
}
