// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Text;
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Net.Csp;
using Starling.Spec;
using Starling.Url;

namespace Starling.Bindings.Tests.Csp;

/// <summary>A worker's script fetch obeys its creator's worker-src, and the
/// worker then has its own policy container.</summary>
[TestClass]
[DoNotParallelize]
public sealed class CspWorkerTests
{
    private const string FetchUrl = "https://w3c.github.io/webappsec-csp/#should-block-request";
    private const string FetchSection = "4.1.2 Should request be blocked by Content Security Policy?";
    private const string RunUrl = "https://html.spec.whatwg.org/multipage/workers.html#run-a-worker";
    private const string RunSection = "10.2.4 Processing model";

    [SpecFact]
    [Spec("csp3", FetchUrl, FetchSection)]
    public async Task Worker_src_none_keeps_the_worker_script_from_loading()
    {
        var hits = new ConcurrentDictionary<string, int>();
        await using var server = await Serve(hits, _ => ("text/javascript", "postMessage('ran');", null));
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        Enforce(page, server.BaseUrl, "worker-src 'none'");
        page.Run("""
            var worker = new Worker('w.js');
            worker.onmessage = function (e) { log(e.data); };
            worker.onerror = function () { log('error'); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("error");
        hits.GetValueOrDefault("/w.js").Should().Be(0);
    }

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task A_worker_obeys_the_policy_of_its_own_response()
    {
        var hits = new ConcurrentDictionary<string, int>();
        await using var other = await Serve(hits, _ => ("text/javascript", "1", null));
        await using var server = await Serve(new ConcurrentDictionary<string, int>(), _ => ("text/javascript", $$"""
            var failure = 'none';
            try { importScripts('{{other.BaseUrl}}/lib.js'); } catch (e) { failure = e.name; }
            fetch('{{other.BaseUrl}}/data').then(function () { return 'read'; }, function (e) { return e.name; })
              .then(function (f) { postMessage(failure + '|' + f); });
            """, "script-src 'self'; connect-src 'self'"));
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        page.Run("""
            var worker = new Worker('w.js');
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("NetworkError|TypeError");
        hits.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", RunUrl, RunSection)]
    public async Task A_data_worker_inherits_its_creator_policy()
    {
        var hits = new ConcurrentDictionary<string, int>();
        await using var server = await Serve(hits, _ => ("text/plain", "x", null));
        using var page = new LoopbackPage(server.BaseUrl + "/index.html");
        Enforce(page, server.BaseUrl, "connect-src 'none'");
        var source = $"fetch('{server.BaseUrl}/data').then(function () {{ postMessage('read'); }}, function (e) {{ postMessage(e.name); }});";
        page.Run($$"""
            var worker = new Worker('data:text/javascript;base64,{{Convert.ToBase64String(Encoding.UTF8.GetBytes(source))}}');
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("TypeError");
        hits.Should().BeEmpty();
    }

    private static void Enforce(LoopbackPage page, string pageUrl, string policy)
    {
        var url = UrlParser.Parse(pageUrl + "/index.html").Value;
        DocumentCsp.Set(page.Document, new CspList(
            CspSelfOrigin.Of(Origin.Of(url), url),
            [ContentSecurityPolicy.Parse(policy, CspDisposition.Enforce, CspSource.Header)]));
    }

    private static Task<LocalServer> Serve(
        ConcurrentDictionary<string, int> hits, Func<string, (string Type, string Body, string? Policy)> route) =>
        LocalServer.Start(ctx =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            hits.AddOrUpdate(path, 1, static (_, n) => n + 1);
            var (type, body, policy) = route(path);
            ctx.Response.ContentType = type;
            if (policy is not null)
            {
                ctx.Response.Headers["Content-Security-Policy"] = policy;
            }

            ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes(body));
        });
}
