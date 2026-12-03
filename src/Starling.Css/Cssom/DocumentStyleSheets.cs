// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Parser;
using Starling.Dom;

namespace Starling.Css.Cssom;

public static class DocumentStyleSheets
{
    private sealed record ElementSheet(string Source, CssomStyleSheet Sheet);

    private static readonly ConditionalWeakTable<Document, List<CssomStyleSheet>> DocumentSheets = new();
    private static readonly ConditionalWeakTable<Element, ElementSheet> ElementSheets = new();

    extension(Document document)
    {
        public IReadOnlyList<CssomStyleSheet> StyleSheets => DocumentSheets.GetValue(document, static doc =>
        {
            var sheets = new List<CssomStyleSheet>();
            foreach (var element in doc.DescendantElements())
            {
                if (element.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    sheets.Add(Parse(element.TextContent ?? string.Empty));
                }
            }

            return sheets;
        });
    }

    extension(Element element)
    {
        public CssomStyleSheet? Sheet
        {
            get
            {
                if (!element.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var source = element.TextContent ?? string.Empty;
                if (!ElementSheets.TryGetValue(element, out var entry) || entry.Source != source)
                {
                    entry = new(source, Parse(source));
                    ElementSheets.AddOrUpdate(element, entry);
                }

                return entry.Sheet;
            }
        }
    }

    private static CssomStyleSheet Parse(string source) => new(CssParser.ParseStyleSheet(source, StyleOrigin.Author));
}
