// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Html;
using Starling.Js.Hosting;
using Starling.Net;
using Starling.Net.Csp;
using Starling.Net.Fetch;
using Starling.Spec;
using Starling.Url;

namespace Starling.Engine.Tests.Csp;

/// <summary>A fetcher cache that documents with different policies share answers each document by its own policy.</summary>
[TestClass]
public sealed class CspSharedCacheTests
{
    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#should-block-request", "4.1.2 Should request be blocked by Content Security Policy?")]
    public async Task A_sheet_one_policy_blocked_still_loads_for_a_document_whose_policy_allows_it()
    {
        await using var server = CspTestServer.Start();
        server.Serve("/a.css", new CspTestServer.Route("text/css", "p { color: red }"));
        var pageUrl = UrlParser.Parse(server.Origin + "/").Value;
        var sheetUrl = UrlParser.Parse(server.Origin + "/a.css").Value;
        using var http = new StarlingHttpClient();
        using var fetcher = new StylesheetFetcher(NullLoggerFactory.Instance, http, TestFetchClients.Create(pageUrl, Origin.Of(pageUrl)));
        var strict = HtmlParser.Parse("<link rel=stylesheet href=/a.css>");
        DocumentCsp.Set(strict, new CspList(
            CspSelfOrigin.Of(Origin.Of(pageUrl), pageUrl),
            [ContentSecurityPolicy.Parse("style-src 'none'", CspDisposition.Enforce, CspSource.Header)]));
        var open = HtmlParser.Parse("<link rel=stylesheet href=/a.css>");

        var blocked = await fetcher.FetchSheetAsync(sheetUrl, CorsSettings.NoCors, strict.GetElementsByTagName("link")[0], CancellationToken.None);
        var allowed = await fetcher.FetchSheetAsync(sheetUrl, CorsSettings.NoCors, open.GetElementsByTagName("link")[0], CancellationToken.None);
        var blockedFromCache = await fetcher.FetchSheetAsync(sheetUrl, CorsSettings.NoCors, strict.GetElementsByTagName("link")[0], CancellationToken.None);

        blocked.Should().BeNull();
        allowed.Should().NotBeNull();
        blockedFromCache.Should().BeNull();
        server.Hits("/a.css").Should().Be(1);
    }
}
