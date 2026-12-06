// SPDX-License-Identifier: Apache-2.0
using Starling.Net;
using Starling.Net.Csp;
using Origin = global::Starling.Url.Origin;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine.Tests;

/// <summary>Fetch clients for a document without a Content Security Policy.</summary>
internal static class TestFetchClients
{
    public static FetchClient Create(StarlingUrl url, Origin origin) =>
        new(url, origin, new CspList(CspSelfOrigin.Of(origin, url), []), new LocalFileGuard(LocalFileAccess.Strict.ForTopLevel(url), static _ => { }),
            new Net.Fetch.LiveReferrerPolicy(Net.Fetch.ReferrerPolicy.Unset));
}
