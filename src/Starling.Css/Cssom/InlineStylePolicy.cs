// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>Which inline style a Content Security Policy check is for.</summary>
public enum InlineStyleKind
{
    Unknown = 0,

    /// <summary>The text of a <c>&lt;style&gt;</c> element.</summary>
    StyleElement,

    /// <summary>A <c>style</c> attribute that markup or <c>setAttribute</c> set.</summary>
    StyleAttribute,
}

/// <summary>
/// The host's Content Security Policy check for inline styles. A document
/// without a check, which is every document without a policy, allows all
/// inline styles.
/// </summary>
public static class InlineStylePolicy
{
    private static readonly ConditionalWeakTable<Document, Func<Element, InlineStyleKind, string, bool>> Checks = [];

    // CSSOM "update style attribute" writes the attribute without the CSP
    // check, so the value it wrote is not re-checked as markup.
    private static readonly ConditionalWeakTable<Element, string> CssomValues = [];

    // Keeps the style cascade free of table lookups until some document has a policy.
    private static volatile bool s_anyChecks;

    /// <summary>Installs <paramref name="allows"/> for <paramref name="document"/>.
    /// It returns whether a style may apply, and reports any violation itself.</summary>
    public static void Set(Document document, Func<Element, InlineStyleKind, string, bool> allows)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(allows);
        Checks.AddOrUpdate(document, allows);
        s_anyChecks = true;
    }

    /// <summary>Whether the inline style <paramref name="source"/> of
    /// <paramref name="element"/> applies.</summary>
    public static bool Allows(Element element, InlineStyleKind kind, string source)
    {
        if (!s_anyChecks || element.OwnerDocument is not { } document || !Checks.TryGetValue(document, out var allows))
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
        if (s_anyChecks)
        {
            CssomValues.AddOrUpdate(element, value);
        }
    }
}
