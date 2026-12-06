// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net.Fetch;

namespace Starling.Js.Hosting;

/// <summary>
/// The referrer policy of each document's policy container, and the referrer
/// its navigation sent. A document without an entry has the empty policy,
/// which fetches read as the default, and an empty referrer.
/// </summary>
public static class DocumentReferrers
{
    private static readonly ConditionalWeakTable<Document, State> States = [];

    /// <summary>The policy of <paramref name="document"/>'s policy container.
    /// <see cref="ReferrerPolicy.Unset"/> means the default policy.</summary>
    public static ReferrerPolicy PolicyOf(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return States.TryGetValue(document, out var state) ? state.Policy.Value : ReferrerPolicy.Unset;
    }

    /// <summary>The policy of <paramref name="document"/>'s policy container, which
    /// later <c>&lt;meta name=referrer&gt;</c> elements change in place.</summary>
    public static LiveReferrerPolicy LivePolicyOf(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return States.GetValue(document, static _ => new State()).Policy;
    }

    /// <summary>The value of <c>document.referrer</c>: the <c>Referer</c> its navigation sent, or empty.</summary>
    public static string ReferrerOf(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return States.TryGetValue(document, out var state) ? state.Referrer : "";
    }

    /// <summary>Opens the policy container of a document loaded from a response:
    /// the policy of its <c>Referrer-Policy</c> header, then each parsed
    /// <c>&lt;meta name=referrer&gt;</c> in tree order.</summary>
    /// <param name="document">The parsed document.</param>
    /// <param name="headerPolicy">The policy the response header delivered, or <see cref="ReferrerPolicy.Unset"/>.</param>
    /// <param name="referrer">The <c>Referer</c> the navigation sent, or null for none.</param>
    public static void Open(Document document, ReferrerPolicy headerPolicy, string? referrer)
    {
        ArgumentNullException.ThrowIfNull(document);
        var state = States.GetValue(document, static _ => new State());
        state.Policy.Value = headerPolicy;
        state.Referrer = referrer ?? "";
        foreach (var element in document.DescendantElements())
        {
            MetaInserted(element);
        }
    }

    /// <summary>HTML §4.2.5.2 <c>referrer</c> metadata name, for a meta element
    /// that is now in the document. Does nothing for any other element.</summary>
    public static void MetaInserted(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.LocalName != "meta"
            || element.Namespace != Element.HtmlNamespace
            || element.OwnerDocument is not { } document
            || !ReferenceEquals(element.GetRootNode(new GetRootNodeOptions(Composed: false)), document)
            || !string.Equals(element.GetAttribute("name"), "referrer", StringComparison.OrdinalIgnoreCase)
            || element.GetAttribute("content") is not { Length: > 0 } content)
        {
            return;
        }

        var policy = content.Trim().ToLowerInvariant() switch
        {
            "never" => ReferrerPolicy.NoReferrer,
            "default" => Referrers.DefaultPolicy,
            "always" => ReferrerPolicy.UnsafeUrl,
            "origin-when-crossorigin" => ReferrerPolicy.OriginWhenCrossOrigin,
            var keyword => FetchKeywords.TryParse(keyword, out ReferrerPolicy parsed) ? parsed : ReferrerPolicy.Unset,
        };
        if (policy != ReferrerPolicy.Unset)
        {
            States.GetValue(document, static _ => new State()).Policy.Value = policy;
        }
    }

    /// <summary>HTML §4.2.5.2: a connected meta element whose <c>name</c> or
    /// <c>content</c> changed sets the policy as an inserted one does.</summary>
    public static void MetaAttributeChanged(Element element, string attributeName)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (attributeName is "name" or "content")
        {
            MetaInserted(element);
        }
    }

    /// <summary>The policy of a request <paramref name="element"/> starts: its
    /// <c>referrerpolicy</c> attribute, else its document's policy.</summary>
    public static ReferrerPolicy ForElement(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return AttributePolicy(element) is not ReferrerPolicy.Unset and var own
            ? own
            : element.OwnerDocument is { } document ? PolicyOf(document) : ReferrerPolicy.Unset;
    }

    /// <summary>The policy of a navigation a link or form starts: no referrer
    /// for <c>rel=noreferrer</c>, else <see cref="ForElement"/>.</summary>
    public static ReferrerPolicy ForHyperlink(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.GetAttribute("rel") is { } rel)
        {
            foreach (var token in rel.Split((char[])[' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Equals("noreferrer", StringComparison.OrdinalIgnoreCase))
                {
                    return ReferrerPolicy.NoReferrer;
                }
            }
        }

        return ForElement(element);
    }

    // HTML §2.5.5 referrer policy attributes: an enumerated attribute whose
    // invalid value default and missing value default are the empty string.
    private static ReferrerPolicy AttributePolicy(Element element) =>
        element.GetAttribute("referrerpolicy") is { Length: > 0 } value
        && FetchKeywords.TryParse(value.ToLowerInvariant(), out ReferrerPolicy parsed)
            ? parsed
            : ReferrerPolicy.Unset;

    private sealed class State
    {
        public readonly LiveReferrerPolicy Policy = new(ReferrerPolicy.Unset);

        public string Referrer = "";
    }
}
