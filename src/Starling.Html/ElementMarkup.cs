// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Html;

public static class ElementMarkup
{
    extension(Element element)
    {
        public string InnerHTML
        {
            get => HtmlSerializer.SerializeChildren(element);
            set
            {
                using var reactions = new CustomElementReactionScope(element);
                var fragment = ParseFragment(element, value);

                // HTML "target for HTML insertion": markup set on a template replaces its contents.
                Node target = element is HtmlTemplateElement template ? template.Content : element;
                while (target.FirstChild is { } child)
                {
                    target.RemoveChild(child);
                }

                target.AppendChild(fragment);
            }
        }

        public string OuterHTML
        {
            get => HtmlSerializer.SerializeNode(element);
            set
            {
                // HTML §8.5.2 outerHTML setter.
                var parent = element.ParentNode;
                if (parent is null)
                {
                    return;
                }

                if (parent is Document)
                {
                    throw DomException.Create("NoModificationAllowedError", "Cannot set outerHTML on a child of a document.");
                }

                using var reactions = new CustomElementReactionScope(parent);
                var context = parent as Element ?? BodyContext(element);
                parent.InsertBefore(ParseFragment(context, value), element);
                parent.RemoveChild(element);
            }
        }

        /// <summary>HTML §8.5.3 insertAdjacentHTML.</summary>
        public void InsertAdjacentHTML(string position, string markup)
        {
            Node? context;
            if (position.Equals("beforebegin", StringComparison.OrdinalIgnoreCase)
                || position.Equals("afterend", StringComparison.OrdinalIgnoreCase))
            {
                context = element.ParentNode;
                if (context is null or Document)
                {
                    throw DomException.Create("NoModificationAllowedError", $"insertAdjacentHTML: '{position}' needs a parent element.");
                }
            }
            else if (position.Equals("afterbegin", StringComparison.OrdinalIgnoreCase)
                || position.Equals("beforeend", StringComparison.OrdinalIgnoreCase))
            {
                context = element;
            }
            else
            {
                throw DomException.Create("SyntaxError", $"insertAdjacentHTML: '{position}' is not a valid position.");
            }

            var contextElement = context is Element e
                && !(e.OwnerDocument is { IsHtml: true } && e.LocalName == "html" && e.Namespace == Element.HtmlNamespace)
                ? e
                : BodyContext(element);
            element.TryAdjacentInsertionPoint(position, out var parent, out var before);
            using var reactions = new CustomElementReactionScope(element);
            parent?.InsertBefore(ParseFragment(contextElement, markup), before);
        }
    }

    extension(ShadowRoot shadowRoot)
    {
        /// <summary>HTML <c>ShadowRoot.innerHTML</c>: the fragment is parsed
        /// with the host as the context element.</summary>
        public string InnerHTML
        {
            get => HtmlSerializer.SerializeChildren(shadowRoot);
            set
            {
                using var reactions = new CustomElementReactionScope(shadowRoot);
                var fragment = ParseFragment(shadowRoot.Host, value);
                while (shadowRoot.FirstChild is { } child)
                {
                    shadowRoot.RemoveChild(child);
                }

                shadowRoot.AppendChild(fragment);
            }
        }
    }

    private static Element BodyContext(Element element) =>
        (element.OwnerDocument ?? new Document()).CreateElement("body", Element.HtmlNamespace);

    private static DocumentFragment ParseFragment(Element context, string markup)
    {
        var fragment = HtmlParsing.Backend.ParseFragment(markup, context, context.OwnerDocument ?? new Document());
        foreach (var node in fragment.Descendants())
        {
            if (node is Element { LocalName: "script" } script)
            {
                script.ScriptAlreadyStarted = true;
            }
        }

        return fragment;
    }
}
