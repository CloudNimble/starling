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
                var fragment = ParseFragment(element, value);
                while (element.FirstChild is { } child)
                {
                    element.RemoveChild(child);
                }

                element.AppendChild(fragment);
            }
        }

        public string OuterHTML
        {
            get => HtmlSerializer.SerializeNode(element);
            set
            {
                var parent = element.ParentNode ?? throw new HtmlMarkupException("Cannot set outerHTML on an element with no parent");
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

            parent?.InsertBefore(ParseFragment(parent as Element ?? element, markup), before);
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
