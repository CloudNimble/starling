// SPDX-License-Identifier: Apache-2.0
using System.Collections.Immutable;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Net.Csp;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Bindings;

/// <summary>The CSP document directives <c>base-uri</c>, <c>form-action</c> and <c>sandbox</c>.</summary>
public static class DocumentDirectives
{
    /// <summary>CSP §6.3.1.1 "Is base allowed for document?": whether the
    /// <c>base</c> element <paramref name="baseElement"/> may set the base URL
    /// to <paramref name="url"/>.</summary>
    public static bool AllowsBase(Element baseElement, StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(baseElement);
        ArgumentNullException.ThrowIfNull(url);
        if (DocumentCsp.ForElement(baseElement) is not { IsEmpty: false } list || baseElement.OwnerDocument is not { } document)
        {
            return true;
        }

        // The base URL is read many times, so its verdict is reported once per element and URL.
        if (BaseVerdicts.TryGetValue(baseElement, out var known) && known.Url == url)
        {
            return known.Allowed;
        }

        var verdict = list.CheckDocumentDirective(CspDirective.BaseUri, url, new CspResource.Url(url));
        BaseVerdicts.AddOrUpdate(baseElement, new BaseVerdict(url, !verdict.Blocked));
        CspReporting.Queue(document, null, verdict.Violations);
        return !verdict.Blocked;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Element, BaseVerdict> BaseVerdicts = [];

    private sealed record BaseVerdict(StarlingUrl Url, bool Allowed);

    /// <summary>CSP §6.4.1.1 form-action pre-navigation check for a form of
    /// <paramref name="document"/> that submits to <paramref name="url"/>.</summary>
    internal static bool AllowsFormAction(Document document, StarlingUrl url)
    {
        if (DocumentCsp.For(document) is not { IsEmpty: false } list)
        {
            return true;
        }

        var verdict = list.CheckDocumentDirective(CspDirective.FormAction, url, new CspResource.Url(url));
        CspReporting.Queue(document, null, verdict.Violations);
        return !verdict.Blocked;
    }

    /// <summary>CSP §6.3.2 sandbox: the flags of the enforced policies'
    /// <c>sandbox</c> directives, which a document's response delivered.</summary>
    internal static SandboxingFlagSet SandboxFlags(ImmutableArray<ContentSecurityPolicy> policies)
    {
        var flags = SandboxingFlagSet.None;
        foreach (var policy in policies)
        {
            if (policy.Disposition == CspDisposition.Enforce && policy.Sandbox is { } value)
            {
                flags = flags.Union(SandboxingFlagSet.Parse(value));
            }
        }

        return flags;
    }
}
