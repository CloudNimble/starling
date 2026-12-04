// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Parser;
using Starling.Dom;

namespace Starling.Css.Cssom;

public static class DocumentStyleSheets
{
    private sealed record ElementSheet(string Source, CssomStyleSheet Sheet);

    private static readonly ConditionalWeakTable<Element, ElementSheet> ElementSheets = new();
    private static readonly ConditionalWeakTable<Element, CssomStyleSheet> LinkSheets = new();

    /// <summary>HTML §4.6.8 link type "stylesheet": associates the fetched
    /// <paramref name="parsed"/> sheet with <paramref name="link"/>, or removes
    /// the association when <paramref name="parsed"/> is null. A sheet already
    /// fetched from <paramref name="href"/> is kept, so it keeps its CSSOM
    /// identity and edits. A change invalidates the document's cascade.</summary>
    public static void SetLinkSheet(Element link, StyleSheet? parsed, string? href)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (parsed is null)
        {
            if (!LinkSheets.Remove(link))
            {
                return;
            }
        }
        else
        {
            if (LinkSheets.TryGetValue(link, out var current) && current.Href == href)
            {
                return;
            }

            LinkSheets.AddOrUpdate(link, new CssomStyleSheet(parsed, link, href));
        }

        link.OwnerDocument?.NotifyStyleSheetsChanged();
    }

    extension(Document document)
    {
        /// <summary>The sheets of the document's <c>&lt;style&gt;</c> and
        /// <c>&lt;link&gt;</c> elements, in tree order.</summary>
        public IReadOnlyList<CssomStyleSheet> StyleSheets
        {
            get
            {
                var sheets = new List<CssomStyleSheet>();
                foreach (var element in document.DescendantElements())
                {
                    if (element.Sheet is { } sheet)
                    {
                        sheets.Add(sheet);
                    }
                }

                return sheets;
            }
        }

        /// <summary>CSSOM §6.1.4 <c>adoptedStyleSheets</c> of the document.</summary>
        public IReadOnlyList<CssomStyleSheet> AdoptedStyleSheets
        {
            get => DocumentOrShadowRoot.GetAdoptedStyleSheets(document);
            set => DocumentOrShadowRoot.SetAdoptedStyleSheets(document, value);
        }
    }

    extension(Element element)
    {
        /// <summary>The CSSOM sheet of a <c>&lt;style&gt;</c> element, or of a
        /// connected <c>&lt;link&gt;</c> whose sheet has loaded; null otherwise.
        /// The same <c>&lt;style&gt;</c> sheet is returned, and keeps its CSSOM
        /// edits, until the element's text changes.</summary>
        public CssomStyleSheet? Sheet
        {
            get
            {
                if (element.LocalName.Equals("link", StringComparison.OrdinalIgnoreCase))
                {
                    // HTML §4.2.4: a removed link no longer has a sheet.
                    return element.IsConnected && LinkSheets.TryGetValue(element, out var linkSheet) ? linkSheet : null;
                }

                if (!element.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                // TextContent allocates a new string on each read, so compare values.
                var source = element.TextContent ?? string.Empty;
                if (!ElementSheets.TryGetValue(element, out var entry) || !string.Equals(entry.Source, source, StringComparison.Ordinal))
                {
                    entry = new(source, new CssomStyleSheet(CssParser.ParseStyleSheet(source, StyleOrigin.Author), element));
                    ElementSheets.AddOrUpdate(element, entry);
                }

                return entry.Sheet;
            }
        }
    }
}
