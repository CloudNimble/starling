// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;
using Starling.Net.Csp;
using Starling.Url;

namespace Starling.Bindings;

/// <summary>
/// The CSP list of the environment a script request comes from. A document
/// that the engine loaded has the list its response delivered. An
/// about:blank or about:srcdoc frame document has a copy of its container's
/// list. Any other document gets its own empty list on first use.
/// </summary>
internal static class EnvironmentPolicies
{
    private static readonly Lock CreateLock = new();

    public static CspList Of(JsRealm realm, Document document)
    {
        if (DocumentCsp.For(document) is { } list)
        {
            return list;
        }

        lock (CreateLock)
        {
            if (DocumentCsp.For(document) is { } created)
            {
                return created;
            }

            // HTML: an about:blank or srcdoc document inherits a copy of its
            // creator's policy container. A loop, as script sets the nesting depth.
            var source = document;
            var url = WindowBinding.UrlFor(realm, source);
            while (url is "about:blank" or "about:srcdoc"
                && DocumentCsp.For(source) is null
                && FrameContext.FrameOf(source)?.OwnerDocument is { } container)
            {
                source = container;
                url = DocumentAddress.For(source)?.CurrentUrl ?? WindowBinding.UrlFor(realm, source);
            }

            CspList fresh;
            if (DocumentCsp.For(source) is { } inherited)
            {
                fresh = inherited.Clone();
            }
            else
            {
                var origin = EnvironmentOrigins.Of(realm, document);
                fresh = new CspList(
                    UrlParser.Parse(url) is { IsOk: true } parsed ? CspSelfOrigin.Of(origin, parsed.Value) : new CspSelfOrigin(origin, null),
                    []);
            }

            DocumentCsp.Set(document, fresh);
            return fresh;
        }
    }
}
