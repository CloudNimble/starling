// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;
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

    /// <summary>Makes <paramref name="document"/>'s requests report their
    /// violations, opens it to the inline style checks when it has a policy,
    /// and hides the nonces of its parsed elements. Call once its CSP list is set.</summary>
    public static void Enforce(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (DocumentCsp.For(document) is not { } list)
        {
            return;
        }

        // Set even on an empty list: a meta element can add a policy later.
        list.RequestViolationSink = violation => CspReporting.QueueRequestViolation(document, violation);
        if (list.IsEmpty)
        {
            return;
        }

        document.InlineStyleCheck ??= AllowsStyle;
        if (HasHeaderPolicy(list))
        {
            foreach (var element in document.GetElementsByTagName("*"))
            {
                HideNonce(element);
            }
        }
    }

    /// <summary>HTML nonce hiding for an element that became connected, and
    /// the inline style checks once a meta element gives the document a policy.</summary>
    public static void ElementConnected(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (DocumentCsp.ForElement(element) is not { IsEmpty: false } list)
        {
            return;
        }

        if (element.LocalName == "meta" && element.OwnerDocument is { } document)
        {
            document.InlineStyleCheck ??= AllowsStyle;
        }

        if (HasHeaderPolicy(list))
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
    internal static bool AllowsJavaScriptUrl(JsRealm realm, Document document, string url)
    {
        // An about:blank document checks the copy of its creator's policies it inherits.
        if (EnvironmentPolicies.Of(realm, document) is not { IsEmpty: false } list)
        {
            return true;
        }

        var verdict = list.CheckInline(InlineCheckType.Navigation, InlineElement.None, url);
        CspReporting.Queue(document, null, verdict.Violations);
        return !verdict.Blocked;
    }

    private static bool Allows(Element element, InlineCheckType type, InlineElement facts, string source)
    {
        if (DocumentCsp.ForElement(element) is not { IsEmpty: false } list || element.OwnerDocument is not { } document)
        {
            return true;
        }

        var verdict = list.CheckInline(type, facts, source);
        CspReporting.Queue(document, element, verdict.Violations);
        return !verdict.Blocked;
    }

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
        if (element.OwnerDocument is { } document)
        {
            CspReporting.Queue(document, element, verdict.Violations);
        }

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
