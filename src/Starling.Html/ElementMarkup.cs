// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Html;

public sealed class HtmlMarkupException : Exception
{
    public HtmlMarkupException()
    {
    }
    public HtmlMarkupException(string message) : base(message) { }
    public HtmlMarkupException(string message, Exception innerException) : base(message, innerException) { }
}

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
                var parent = element.ParentNode ?? throw new HtmlMarkupException("Cannot set outerHTML on an element with no parent");
                using var reactions = new CustomElementReactionScope(parent);
                parent.InsertBefore(ParseFragment(parent as Element ?? element, value), element);
                parent.RemoveChild(element);
            }
        }

        public void InsertAdjacentHTML(string position, string markup)
        {
            if (!element.TryAdjacentInsertionPoint(position, out var parent, out var before))
            {
                throw new HtmlMarkupException($"insertAdjacentHTML: '{position}' is not a valid position");
            }

            using var reactions = new CustomElementReactionScope(element);
            parent?.InsertBefore(ParseFragment(parent as Element ?? element, markup), before);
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
