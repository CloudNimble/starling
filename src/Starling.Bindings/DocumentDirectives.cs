// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Net.Csp;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Bindings;

/// <summary>The CSP document directives <c>base-uri</c> and <c>form-action</c>.</summary>
public static class DocumentDirectives
{
    /// <summary>CSP §6.3.1.1 "Is base allowed for document?": whether the
    /// <c>base</c> element <paramref name="baseElement"/> may set the base URL
    /// to <paramref name="url"/>.</summary>
    public static bool AllowsBase(Element baseElement, StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(baseElement);
        ArgumentNullException.ThrowIfNull(url);
        return DocumentCsp.ForElement(baseElement) is not { IsEmpty: false } list
            || !list.CheckDocumentDirective(CspDirective.BaseUri, url, new CspResource.Url(url)).Blocked;
    }

    /// <summary>CSP §6.4.1.1 form-action pre-navigation check for a form of
    /// <paramref name="document"/> that submits to <paramref name="url"/>.</summary>
    internal static bool AllowsFormAction(Document document, StarlingUrl url) =>
        DocumentCsp.For(document) is not { IsEmpty: false } list
        || !list.CheckDocumentDirective(CspDirective.FormAction, url, new CspResource.Url(url)).Blocked;
}
