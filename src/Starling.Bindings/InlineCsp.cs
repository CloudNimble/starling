// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Net.Csp;

namespace Starling.Bindings;

/// <summary>
/// CSP §4.2.3 "Should element's inline behavior be blocked by Content Security
/// Policy?" for inline scripts, event handler attributes, <c>javascript:</c>
/// URLs and inline styles, and HTML nonce hiding.
/// </summary>
public static class InlineCsp
{
    // The cascade asks about a style many times. Its verdict, and so its
    // violation report, is decided once per element and text.
    private static readonly ConditionalWeakTable<Element, StyleVerdict> StyleVerdicts = [];

    private sealed record StyleVerdict(InlineStyleKind Kind, string Source, bool Allowed);

    /// <summary>Opens <paramref name="document"/> to the inline style checks
    /// and hides the nonces of its parsed elements. Call once its CSP list is set.</summary>
    public static void Enforce(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        InlineStylePolicy.Set(document, AllowsStyle);
        if (DocumentCsp.For(document) is { } list && HasHeaderPolicy(list))
        {
            foreach (var element in document.GetElementsByTagName("*"))
            {
                HideNonce(element);
            }
        }
    }

    /// <summary>HTML nonce hiding for an element that became connected.</summary>
    public static void ElementConnected(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (DocumentCsp.ForElement(element) is { } list && HasHeaderPolicy(list))
        {
            HideNonce(element);
        }
    }

    /// <summary>Whether the inline <c>&lt;script&gt;</c> <paramref name="script"/>
    /// with text <paramref name="source"/> may run.</summary>
    internal static bool AllowsScript(Element script, string source) =>
        Allows(script, InlineCheckType.Script, new InlineElement(ReflectedAttributes.GetNonce(script)), source);

    /// <summary>Whether the event handler attribute of <paramref name="element"/> may compile.</summary>
    internal static bool AllowsEventHandler(Element element, string body) =>
        Allows(element, InlineCheckType.ScriptAttribute, InlineElement.None, body);

    /// <summary>Whether <paramref name="document"/> may run a <c>javascript:</c> URL.</summary>
    internal static bool AllowsJavaScriptUrl(Document document, string url) =>
        DocumentCsp.For(document) is not { } list || !list.CheckInline(InlineCheckType.Navigation, InlineElement.None, url).Blocked;

    private static bool Allows(Element element, InlineCheckType type, InlineElement facts, string source) =>
        DocumentCsp.ForElement(element) is not { IsEmpty: false } list || !list.CheckInline(type, facts, source).Blocked;

    private static bool AllowsStyle(Element element, InlineStyleKind kind, string source)
    {
        if (DocumentCsp.ForElement(element) is not { IsEmpty: false } list)
        {
            return true;
        }

        if (StyleVerdicts.TryGetValue(element, out var known) && known.Kind == kind && known.Source == source)
        {
            return known.Allowed;
        }

        var verdict = kind == InlineStyleKind.StyleElement
            ? list.CheckInline(InlineCheckType.Style, new InlineElement(ReflectedAttributes.GetNonce(element)), source)
            : list.CheckInline(InlineCheckType.StyleAttribute, InlineElement.None, source);
        StyleVerdicts.AddOrUpdate(element, new StyleVerdict(kind, source, !verdict.Blocked));
        return !verdict.Blocked;
    }

    private static bool HasHeaderPolicy(CspList list)
    {
        foreach (var policy in list.Policies)
        {
            if (policy.Source == CspSource.Header)
            {
                return true;
            }
        }

        return false;
    }

    // HTML "nonce attributes": a document with a header-delivered policy hides
    // the nonce content attribute, so CSS selectors cannot read it.
    private static void HideNonce(Element element)
    {
        if (element.GetAttribute("nonce") is not { Length: > 0 })
        {
            return;
        }

        var nonce = ReflectedAttributes.GetNonce(element);
        element.SetAttribute("nonce", "");
        ReflectedAttributes.SetNonce(element, nonce);
    }
}
