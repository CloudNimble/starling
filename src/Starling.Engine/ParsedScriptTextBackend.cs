// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Html;

namespace Starling.Engine;

/// <summary>
/// Wraps a parser backend other than the Starling tree builder, which sets the
/// Trusted Types [[ScriptText]] of each <c>script</c> it parses. This gives the
/// scripts the wrapped backend parses the same trusted text, so an inline script
/// is not checked again only because another parser built it.
/// </summary>
internal sealed class ParsedScriptTextBackend(IHtmlParserBackend inner) : IHtmlParserBackend
{
    public string Name => inner.Name;

    public Document Parse(string html, bool scriptingEnabled) => Marked(inner.Parse(html, scriptingEnabled));

    public DocumentFragment ParseFragment(string markup, Element context, Document ownerDocument) =>
        Marked(inner.ParseFragment(markup, context, ownerDocument));

    public Document ParseWithDeclarativeShadowRoots(string html, bool scriptingEnabled) =>
        Marked(inner.ParseWithDeclarativeShadowRoots(html, scriptingEnabled));

    public Document ParseIframeSrcdoc(string html, bool scriptingEnabled) =>
        Marked(inner.ParseIframeSrcdoc(html, scriptingEnabled));

    public DocumentFragment ParseFragmentWithDeclarativeShadowRoots(string markup, Element context, Document ownerDocument) =>
        Marked(inner.ParseFragmentWithDeclarativeShadowRoots(markup, context, ownerDocument));

    // Template contents and declarative shadow roots are separate trees, so each one joins the roots to walk.
    private static T Marked<T>(T parsed)
        where T : Node
    {
        var roots = new Queue<Node>();
        roots.Enqueue(parsed);
        while (roots.TryDequeue(out var root))
        {
            foreach (var node in root.Descendants())
            {
                if (node is Element { ShadowRoot: { } shadow })
                {
                    roots.Enqueue(shadow);
                }

                if (node is HtmlTemplateElement template)
                {
                    roots.Enqueue(template.Content);
                }
                else if (node is Element { LocalName: "script", Namespace: Element.HtmlNamespace } script)
                {
                    ScriptTextSlot.Set(script, script.ChildText);
                }
            }
        }

        return parsed;
    }
}
