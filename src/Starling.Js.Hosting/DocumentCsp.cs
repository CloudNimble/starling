// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net.Csp;

namespace Starling.Js.Hosting;

/// <summary>
/// The CSP list of each document's policy container. A document loaded into a
/// window gets one when it is created. A document without one, such as one
/// from <c>DOMParser</c>, has no policy.
/// </summary>
public static class DocumentCsp
{
    private static readonly ConditionalWeakTable<Document, CspList> Lists = [];

    // Head children parsed before a CSP meta element see only the policies
    // delivered before them. The engine parses a whole document before it
    // fetches or runs anything, so the position decides, not the time.
    private static readonly ConditionalWeakTable<Element, CspList> EarlierLists = [];

    public static void Set(Document document, CspList list) => Lists.AddOrUpdate(document, list);

    /// <summary>The document's CSP list, or null when it has no policy container.</summary>
    public static CspList? For(Document document) => Lists.TryGetValue(document, out var list) ? list : null;

    /// <summary>The policies that govern <paramref name="element"/>: its
    /// document's list, without meta policies that come after a head child the
    /// parser inserted. Null when the document has no policy container.</summary>
    public static CspList? ForElement(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (EarlierLists.TryGetValue(element, out var earlier))
        {
            return earlier;
        }

        return element.OwnerDocument is { } document ? For(document) : null;
    }

    /// <summary>
    /// HTML "Content security policy state" for the parsed document: each
    /// <c>meta http-equiv=Content-Security-Policy</c> child of <c>head</c>
    /// with a non-empty <c>content</c> adds a policy, which governs only the
    /// head children after it.
    /// </summary>
    public static void ApplyParsedMetaPolicies(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (For(document) is not { } list || document.Head is not { } head)
        {
            return;
        }

        List<Element>? before = null;
        for (var child = head.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is not Element element)
            {
                continue;
            }

            if (MetaPolicy(element) is { } policy)
            {
                if (before is { Count: > 0 })
                {
                    var snapshot = list.Snapshot();
                    foreach (var earlier in before)
                    {
                        EarlierLists.AddOrUpdate(earlier, snapshot);
                    }

                    before.Clear();
                }

                list.Add(policy);
            }

            (before ??= []).Add(element);
        }
    }

    /// <summary>HTML "Content security policy state" for a meta element that
    /// script inserts after parsing. Does nothing for any other element.</summary>
    public static void MetaInserted(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.OwnerDocument is { } document && For(document) is { } list && MetaPolicy(element) is { } policy)
        {
            list.Add(policy);
        }
    }

    private static ContentSecurityPolicy? MetaPolicy(Element element)
    {
        if (element.LocalName != "meta"
            || element.Namespace != Element.HtmlNamespace
            || element.ParentNode is not Element { LocalName: "head" }
            || !string.Equals(element.GetAttribute("http-equiv"), "Content-Security-Policy", StringComparison.OrdinalIgnoreCase)
            || element.GetAttribute("content") is not { Length: > 0 } content)
        {
            return null;
        }

        var policy = ContentSecurityPolicy.Parse(content, CspDisposition.Enforce, CspSource.Meta);
        return policy.IsEmpty ? null : policy;
    }
}
