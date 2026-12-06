// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Bindings.Backend;
using Starling.Js.Modules;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Spec;
using Starling.Url;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class ModuleHostBytesTests
{
    // A UTF-16 byte order mark, a NUL and bytes that are not valid UTF-8: text
    // decoding drops or replaces each of them.
    private static readonly byte[] s_raw = [0xFF, 0xFE, 0x00, 0x80, 0xC3];

    [SpecFact]
    [Spec("tc39-import-bytes", "https://tc39.es/proposal-import-bytes/", "Bytes module")]
    public async Task Bytes_module_imports_receive_the_response_bytes_unchanged()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 200;
            if (ctx.Request.Url!.AbsolutePath == "/data.bin")
            {
                ctx.Response.OutputStream.Write(s_raw);
            }
        });
        var dataUrl = "data:application/octet-stream;base64," + Convert.ToBase64String(s_raw);
        var entry = $$"""
            import data from './data.bin' with { type: 'bytes' };
            import empty from './empty.bin' with { type: 'bytes' };
            import inline from '{{dataUrl}}' with { type: 'bytes' };
            globalThis.out = [Array.from(data), empty.length, Array.from(inline)].join('|');
            """;
        var runtime = new JsRuntime();
        using var http = new StarlingHttpClient();
        var documentUrl = UrlParser.Parse(server.BaseUrl + "/index.html").Value;
        var host = new StarlingModuleHost(() => documentUrl, (url, _, _) =>
            Task.FromResult<string?>(url.Path.EndsWith("/entry.js", StringComparison.Ordinal) ? entry : null), http, () => Client(documentUrl));

        await Task.Run(() => new ModuleLoader(runtime, host).LoadAndEvaluate("./entry.js"));

        runtime.GetGlobal("out").AsString.Should().Be("255,254,0,128,195|0|255,254,0,128,195");
    }

    [TestMethod]
    public async Task Http_read_returns_the_body_bytes_and_null_for_an_error_status()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/data.bin")
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.OutputStream.Write(s_raw);
            }
            else
            {
                ctx.Response.StatusCode = 404;
            }
        });
        using var http = new StarlingHttpClient();
        var host = NewHost(http, server.BaseUrl);

        (await host.FetchBytesAsync(server.BaseUrl + "/data.bin", CancellationToken.None)).Should().Equal(s_raw);
        (await host.FetchBytesAsync(server.BaseUrl + "/missing.bin", CancellationToken.None)).Should().BeNull();
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#http-redirect-fetch", "HTTP-redirect fetch")]
    public async Task Http_read_follows_a_redirect_to_the_bytes_it_points_at()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/moved.bin")
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.RedirectLocation = "/data.bin";
                ctx.Response.OutputStream.Write("redirect page"u8);
            }
            else
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.OutputStream.Write(s_raw);
            }
        });
        using var http = new StarlingHttpClient();
        var host = NewHost(http, server.BaseUrl);

        (await host.FetchBytesAsync(server.BaseUrl + "/moved.bin", CancellationToken.None)).Should().Equal(s_raw);
    }

    // A bytes module is fetched in cors mode, so the document shares the server's origin.
    private static StarlingModuleHost NewHost(StarlingHttpClient http, string baseUrl)
    {
        var documentUrl = UrlParser.Parse(baseUrl + "/").Value;
        return new(() => documentUrl, (_, _, _) => Task.FromResult<string?>(null), http, () => Client(documentUrl));
    }

    private static Starling.Net.FetchClient Client(global::Starling.Url.Url documentUrl) =>
        new(documentUrl, global::Starling.Url.Origin.Of(documentUrl), NoPolicy(documentUrl), NoLocalFiles(),
            new Starling.Net.Fetch.LiveReferrerPolicy(Starling.Net.Fetch.ReferrerPolicy.Unset));

    private static Starling.Net.LocalFileGuard NoLocalFiles() => new(Starling.Net.LocalFileReads.None.Instance, static _ => { });

    private static Starling.Net.Csp.CspList NoPolicy(global::Starling.Url.Url url) =>
        new(Starling.Net.Csp.CspSelfOrigin.Of(global::Starling.Url.Origin.Of(url), url), []);
}
