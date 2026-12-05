// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>
/// Applies a document's <see cref="Document.InlineStyleCheck"/>. A document
/// without a check, which is every document without a policy, allows all
/// inline styles, and its style lookups read only that one property.
/// </summary>
public static class InlineStylePolicy
{
    // CSSOM "update style attribute" writes the attribute without the CSP
    // check, so the value it wrote is not re-checked as markup. Only elements
    // of documents with a check are recorded.
    private static readonly ConditionalWeakTable<Element, string> CssomValues = [];

    /// <summary>Whether the inline style <paramref name="source"/> of
    /// <paramref name="element"/> applies.</summary>
    public static bool Allows(Element element, InlineStyleKind kind, string source)
    {
        if (element.OwnerDocument?.InlineStyleCheck is not { } allows)
        {
            return true;
        }

        if (kind == InlineStyleKind.StyleAttribute && CssomValues.TryGetValue(element, out var written) && written == source)
        {
            return true;
        }

        return allows(element, kind, source);
    }

    internal static void CssomWrote(Element element, string value)
    {
        if (element.OwnerDocument?.InlineStyleCheck is not null)
        {
            CssomValues.AddOrUpdate(element, value);
        }
    }
}
