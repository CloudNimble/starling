// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Dom;

/// <summary>The <c>text</c> members of <c>script</c>, <c>title</c> and <c>a</c>,
/// <c>HTMLScriptElement.supports()</c> and <c>HTMLMapElement.areas</c>.</summary>
public static class HtmlTextMembers
{
    extension(Element element)
    {
        /// <summary>The child text content: the data of the Text children only.
        /// Setting it replaces every child with one Text node.</summary>
        public string ChildText
        {
            get
            {
                StringBuilder? text = null;
                string? single = null;
                for (var child = element.FirstChild; child is not null; child = child.NextSibling)
                {
                    if (child is not Text node)
                    {
                        continue;
                    }

                    if (single is null)
                    {
                        single = node.Data;
                    }
                    else
                    {
                        (text ??= new StringBuilder(single)).Append(node.Data);
                    }
                }

                return text?.ToString() ?? single ?? string.Empty;
            }
            set => element.TextContent = value;
        }

        /// <summary>The descendant text content. Setting it replaces every child with one Text node.</summary>
        public string DescendantText
        {
            get => element.TextContent;
            set => element.TextContent = value;
        }

        /// <summary>The <c>area</c> descendants of a <c>map</c>, in tree order.</summary>
        public IEnumerable<Element> MapAreas => element.DescendantElements().Where(static e => e.LocalName == "area" && e.Namespace == Element.HtmlNamespace);
    }

    /// <summary>HTML <c>HTMLScriptElement.supports()</c>: the script types this
    /// user agent knows. The match is case-sensitive.</summary>
    public static bool SupportsScriptType(string type) => type is "classic" or "module" or "importmap" or "speculationrules";
}
