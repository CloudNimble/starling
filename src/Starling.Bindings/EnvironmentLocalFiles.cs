// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Url;

namespace Starling.Bindings;

/// <summary>The local file guard that a realm's requests for a document read through.</summary>
internal static class EnvironmentLocalFiles
{
    /// <summary>The guard of <paramref name="document"/>. A document that its
    /// host gave none, and that no such document contains, reads strictly and
    /// logs refusals to <paramref name="realm"/>'s console.</summary>
    internal static LocalFileGuard Of(JsRealm realm, Document document) =>
        DocumentLocalFiles.For(document) ?? new LocalFileGuard(
            UrlParser.Parse(WindowBinding.UrlFor(realm, document)) is { IsOk: true } url
                ? LocalFileAccess.Strict.ForTopLevel(url.Value)
                : LocalFileReads.None.Instance,
            message => realm.ConsoleSink(Js.Runtime.ConsoleLevel.Error, message));
}
