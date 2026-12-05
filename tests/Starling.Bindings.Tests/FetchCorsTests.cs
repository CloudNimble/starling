// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary><c>fetch()</c> and <c>XMLHttpRequest</c> across two loopback origins.</summary>
[TestClass]
public sealed class FetchCorsTests
{
    private const string Fetch = "fetch";
    private const string CorsCheckUrl = "https://fetch.spec.whatwg.org/#cors-check";
    private const string CorsCheckSection = "CORS check";
    private const string RedirectUrl = "https://fetch.spec.whatwg.org/#http-redirect-fetch";
    private const string RedirectSection = "HTTP-redirect fetch";

    [SpecFact]
    [Spec(Fetch, CorsCheckUrl, CorsCheckSection)]
    public async Task Cross_origin_fetch_without_cors_headers_rejects()
    {
        await using var other = await LocalServer.Start(ctx => Write(ctx, "secret"));
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            fetch('{{other.BaseUrl}}/data').then(function (r) { return r.text(); })
                .then(function (t) { log('read:' + t); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("TypeError");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-send()-method", "The send() method")]
    public async Task Cross_origin_xhr_without_cors_headers_fires_error()
    {
        await using var other = await LocalServer.Start(ctx => Write(ctx, "secret"));
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            var x = new XMLHttpRequest();
            x.open('GET', '{{other.BaseUrl}}/data');
            x.onload = function () { log('load:' + x.responseText); };
            x.onerror = function () { log(['error', x.status, x.responseText].join(',')); };
            x.send();
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("error,0,");
    }

    [SpecFact]
    [Spec(Fetch, RedirectUrl, RedirectSection)]
    public async Task Fetch_follows_a_redirect_and_reports_the_final_url()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/start")
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.Headers["Location"] = "/final";
                return;
            }

            Write(ctx, "arrived");
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            fetch('/start').then(function (r) {
                return r.text().then(function (t) { log([r.status, r.redirected, r.url === location.origin + '/final', r.type, t].join(',')); });
            }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("200,true,true,basic,arrived");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#abortsignal-signal-abort", "signal abort")]
    public void Dependent_signals_are_aborted_before_the_abort_event_fires()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var c = new AbortController();
            var d = AbortSignal.any([c.signal]);
            c.signal.onabort = function () { log('source:' + d.aborted); };
            d.onabort = function () { log('dependent'); };
            c.abort();
            """);

        page.Log.Should().Equal("source:true", "dependent");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-withcredentials-attribute", "The withCredentials attribute")]
    public async Task Xhr_with_credentials_sends_cookies_cross_origin_only_when_set()
    {
        var cookies = new ConcurrentQueue<string>();
        await using var other = await LocalServer.Start(ctx =>
        {
            cookies.Enqueue(ctx.Request.Headers["Cookie"] ?? "none");
            ctx.Response.Headers["Access-Control-Allow-Origin"] = ctx.Request.Headers["Origin"];
            ctx.Response.Headers["Access-Control-Allow-Credentials"] = "true";
        });
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Http.CookieJar!.StoreFromHeaders(Url.UrlParser.Parse(other.BaseUrl + "/").Value, ["other=1; Path=/"]);
        page.Run($$"""
            function send(credentials, next) {
                var x = new XMLHttpRequest();
                x.open('GET', '{{other.BaseUrl}}/data');
                x.withCredentials = credentials;
                x.onloadend = function () { log(x.status); if (next) { next(); } };
                x.send();
            }
            send(false, function () { send(true); });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("200", "200");
        cookies.Should().Equal("none", "other=1");
    }

    [SpecFact]
    [Spec(Fetch, CorsCheckUrl, CorsCheckSection)]
    public async Task A_file_page_reads_an_http_response_only_through_cors()
    {
        await using var closed = await LocalServer.Start(ctx => Write(ctx, "secret"));
        await using var open = await LocalServer.Start(ctx =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            Write(ctx, "origin=" + ctx.Request.Headers["Origin"]);
        });
        using var page = new LoopbackPage("file:///tmp/page.html");
        page.Run($$"""
            fetch('{{closed.BaseUrl}}/data').then(function (r) { return r.text(); })
                .then(function (t) { log('read:' + t); }, function (e) { log(e.name); })
                .then(function () { return fetch('{{open.BaseUrl}}/data'); })
                .then(function (r) { return r.text(); })
                .then(function (t) { log(t); }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("TypeError", "origin=null");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#concept-origin-opaque", "opaque origin")]
    public async Task A_file_page_cannot_fetch_another_file_page_blob_url()
    {
        using var http = new Starling.Net.StarlingHttpClient();
        using var owner = new LoopbackPage("file:///tmp/a.html", http);
        using var reader = new LoopbackPage("file:///tmp/b.html", http);
        owner.Run("""
            var url = URL.createObjectURL(new Blob(['secret']));
            log(url);
            fetch(url).then(function (r) { return r.text(); }).then(function (t) { log('own:' + t); }, function (e) { log(e.name); });
            """);
        await owner.PumpUntilLogged(2);

        reader.Run($$"""
            fetch('{{owner.Log[0]}}').then(function (r) { return r.text(); }).then(function (t) { log('read:' + t); }, function (e) { log(e.name); });
            """);
        await reader.PumpUntilLogged(1);

        owner.Log[1].Should().Be("own:secret");
        reader.Log.Should().Equal("TypeError");
    }

    // A data: page stands in for a data: frame, which has no script realm of its own here.
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#concept-origin-opaque", "opaque origin")]
    public async Task A_data_page_is_cross_origin_with_a_file_page()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            Write(ctx, "origin=" + ctx.Request.Headers["Origin"]);
        });
        using var http = new Starling.Net.StarlingHttpClient();
        using var owner = new LoopbackPage("file:///tmp/a.html", http);
        using var reader = new LoopbackPage("data:text/html,frame", http);
        owner.Run("log(URL.createObjectURL(new Blob(['secret'])));");

        reader.Run($$"""
            fetch('{{owner.Log[0]}}').then(function (r) { return r.text(); }).then(function (t) { log('read:' + t); }, function (e) { log(e.name); })
                .then(function () { return fetch('{{server.BaseUrl}}/data'); })
                .then(function (r) { return r.text(); })
                .then(function (t) { log(t); }, function (e) { log(e.name); });
            """);
        await reader.PumpUntilLogged(2);

        reader.Log.Should().Equal("TypeError", "origin=null");
    }

    [SpecFact]
    [Spec(Fetch, CorsCheckUrl, CorsCheckSection)]
    public async Task A_cors_response_exposes_only_safelisted_and_exposed_headers()
    {
        await using var other = await LocalServer.Start(ctx =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = ctx.Request.Headers["Origin"];
            ctx.Response.Headers["Access-Control-Expose-Headers"] = "X-Shown";
            ctx.Response.Headers["X-Shown"] = "1";
            ctx.Response.Headers["X-Hidden"] = "2";
            Write(ctx, "shared");
        });
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            fetch('{{other.BaseUrl}}/data').then(function (r) {
                return r.text().then(function (t) {
                    log([r.type, t, r.headers.get('x-shown'), r.headers.get('x-hidden'), r.headers.get('content-type')].join(','));
                });
            }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("cors,shared,1,,text/plain");
    }

    [SpecFact]
    [Spec(Fetch, CorsCheckUrl, CorsCheckSection)]
    public async Task A_blocked_fetch_reports_the_reason_on_the_console()
    {
        await using var other = await LocalServer.Start(ctx => Write(ctx, "secret"));
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            fetch('{{other.BaseUrl}}/data').catch(function (e) { log(e.message); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("Failed to fetch");
        page.Errors.Should().ContainSingle().Which.Should().Contain($"Fetch API cannot load {other.BaseUrl}/data");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#concept-filtered-response-opaque", "Opaque filtered response")]
    public async Task A_no_cors_fetch_gives_an_opaque_response()
    {
        await using var other = await LocalServer.Start(ctx => Write(ctx, "secret"));
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            fetch('{{other.BaseUrl}}/data', { mode: 'no-cors' }).then(function (r) {
                return r.text().then(function (t) { log([r.type, r.status, r.url, r.body, '[' + t + ']'].join(',')); });
            }, function (e) { log(e.name); });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("opaque,0,,,[]");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#forbidden-request-header", "Forbidden request-header")]
    public async Task Script_cannot_send_a_forbidden_request_header()
    {
        var received = new ConcurrentQueue<string>();
        await using var server = await LocalServer.Start(ctx =>
            received.Enqueue($"{ctx.Request.Headers["Cookie"] ?? "none"}|{ctx.Request.Headers["X-Ok"]}"));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            fetch('/a', { headers: { Cookie: 'forged=1', 'X-Ok': 'fetch' } }).then(function () {
                var x = new XMLHttpRequest();
                x.open('GET', '/b');
                x.setRequestHeader('Cookie', 'forged=1');
                x.setRequestHeader('X-Ok', 'xhr');
                x.onloadend = function () { log('done'); };
                x.send();
            });
            """);

        await page.PumpUntilLogged(1);

        received.Should().Equal("none|fetch", "none|xhr");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-responseurl-attribute", "The responseURL getter")]
    public async Task Xhr_follows_redirects_and_reports_the_response_url()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            if (ctx.Request.Url!.AbsolutePath == "/start")
            {
                ctx.Response.StatusCode = 307;
                ctx.Response.Headers["Location"] = "/final";
                return;
            }

            Write(ctx, ctx.Request.HttpMethod + ":" + new StreamReader(ctx.Request.InputStream).ReadToEnd());
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var x = new XMLHttpRequest();
            x.open('POST', '/start#frag');
            x.onload = function () { log([x.status, x.responseURL === location.origin + '/final', x.responseText].join(',')); };
            x.send('body');
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("200,true,POST:body");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-open()-method", "The open() method")]
    [DataRow("'TRACE', '/'", "SecurityError")]
    [DataRow("'a b', '/'", "SyntaxError")]
    [DataRow("'GET', 'http://['", "SyntaxError")]
    public void Xhr_open_rejects_forbidden_methods_and_bad_urls(string args, string expected)
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run($$"""
            try { new XMLHttpRequest().open({{args}}); log('opened'); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal(expected);
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-withcredentials-attribute", "The withCredentials attribute")]
    public async Task With_credentials_cannot_change_once_sent()
    {
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var x = new XMLHttpRequest();
            x.open('GET', '/');
            x.send();
            try { x.withCredentials = true; log('changed'); } catch (e) { log(e.name); }
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("InvalidStateError");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#abort-fetch", "Abort fetch")]
    public async Task Aborting_after_the_headers_errors_the_body_with_the_reason()
    {
        var release = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            ctx.Response.SendChunked = true;
            await ctx.Response.OutputStream.WriteAsync("first"u8.ToArray());
            await ctx.Response.OutputStream.FlushAsync();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var c = new AbortController();
            fetch('/slow', { signal: c.signal }).then(function (r) {
                var reader = r.body.getReader();
                return reader.read().then(function (first) {
                    log(new TextDecoder().decode(first.value));
                    c.abort('stop');
                    return reader.read();
                }).then(function () { log('read'); }, function (e) { log('error:' + e); });
            });
            """);

        await page.PumpUntilLogged(2);
        release.SetResult();

        page.Log.Should().Equal("first", "error:stop");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#abort-fetch", "Abort fetch")]
    public async Task Aborting_before_the_response_rejects_with_the_reason()
    {
        var release = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async _ => await release.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var c = new AbortController();
            fetch('/slow', { signal: c.signal }).then(function () { log('resolved'); }, function (e) { log(e.name); });
            setTimeout(function () { c.abort(); }, 50);
            """);

        await page.PumpUntilLogged(1);
        release.SetResult();

        page.Log.Should().Equal("AbortError");
    }

    [SpecFact]
    [Spec(Fetch, "https://fetch.spec.whatwg.org/#abort-fetch", "Abort fetch")]
    public async Task Aborting_errors_both_branches_of_a_cloned_body()
    {
        var release = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            ctx.Response.SendChunked = true;
            await ctx.Response.OutputStream.WriteAsync("first"u8.ToArray());
            await ctx.Response.OutputStream.FlushAsync();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var c = new AbortController();
            fetch('/slow', { signal: c.signal }).then(function (r) {
                var copy = r.clone();
                c.abort('stop');
                r.text().then(function () { log('original read'); }, function (e) { log('original:' + e); });
                copy.text().then(function () { log('copy read'); }, function (e) { log('copy:' + e); });
            });
            """);

        await page.PumpUntilLogged(2);
        release.SetResult();

        page.Log.Should().BeEquivalentTo("original:stop", "copy:stop");
    }

    [TestMethod]
    public async Task Unread_response_bodies_do_not_stall_later_fetches()
    {
        await using var server = await LocalServer.Start(ctx => Write(ctx, new string('x', 200_000)));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var left = 20;
            function next() {
                if (left-- > 0) { fetch('/unread').then(next); return; }
                fetch('/read').then(function (r) { return r.text(); }).then(function (t) { log(t.length); });
            }
            next();
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("200000");
    }

    [TestMethod]
    public async Task Disposing_the_page_closes_an_unread_response_body()
    {
        var closed = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            ctx.Response.SendChunked = true;
            try
            {
                for (var i = 0; i < 400; i++)
                {
                    await ctx.Response.OutputStream.WriteAsync(new byte[16 * 1024]);
                    await ctx.Response.OutputStream.FlushAsync();
                    await Task.Delay(25);
                }
            }
            catch (Exception ex) when (ex is System.Net.HttpListenerException or IOException or ObjectDisposedException)
            {
                closed.TrySetResult();
            }
        });
        var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("fetch('/endless').then(function () { log('headers'); });");
        await page.PumpUntilLogged(1);

        page.Dispose();

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static void Write(System.Net.HttpListenerContext ctx, string body)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        ctx.Response.ContentType = "text/plain";
        ctx.Response.OutputStream.Write(bytes);
    }
}
