// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The table and image map collections (HTML §4.9 and §4.8.13) that
/// the generated bindings expose as live HTMLCollections.</summary>
public static class HtmlTableMembers
{
    extension(Element element)
    {
        /// <summary>HTML <c>table.tBodies</c>: the tbody children.</summary>
        public IEnumerable<Element> TBodies => HtmlChildren(element, "tbody");

        /// <summary>HTML <c>table.rows</c>: rows of thead children, then tr children
        /// and rows of tbody children, then rows of tfoot children.</summary>
        public IEnumerable<Element> TableRows
        {
            get
            {
                foreach (var head in HtmlChildren(element, "thead"))
                {
                    foreach (var row in HtmlChildren(head, "tr"))
                    {
                        yield return row;
                    }
                }

                foreach (var child in HtmlChildren(element, "tr", "tbody"))
                {
                    if (child.LocalName == "tr")
                    {
                        yield return child;
                        continue;
                    }

                    foreach (var row in HtmlChildren(child, "tr"))
                    {
                        yield return row;
                    }
                }

                foreach (var foot in HtmlChildren(element, "tfoot"))
                {
                    foreach (var row in HtmlChildren(foot, "tr"))
                    {
                        yield return row;
                    }
                }
            }
        }

        /// <summary>HTML <c>thead.rows</c>, <c>tbody.rows</c> and <c>tfoot.rows</c>.</summary>
        public IEnumerable<Element> SectionRows => HtmlChildren(element, "tr");

        /// <summary>HTML <c>tr.cells</c>: the td and th children.</summary>
        public IEnumerable<Element> Cells => HtmlChildren(element, "td", "th");

        /// <summary>HTML <c>map.areas</c>: the area descendants.</summary>
        public IEnumerable<Element> Areas =>
            element.DescendantElements().Where(e => e.Namespace == Element.HtmlNamespace && e.LocalName == "area");
    }

    private static IEnumerable<Element> HtmlChildren(Element parent, string localName, string? otherLocalName = null)
    {
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Element { Namespace: Element.HtmlNamespace } element
                && (element.LocalName == localName || element.LocalName == otherLocalName))
            {
                yield return element;
            }
        }
    }
}
