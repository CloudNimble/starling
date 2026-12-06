// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class FrameOriginTests
{
    private const string Html = "html";
    private const string CrossOrigin = "https://html.spec.whatwg.org/multipage/nav-history-apis.html#crossoriginproperties-(-o-)";
    private const string CrossOriginSection = "7.2.1.3.1 CrossOriginProperties";

    // Each probe logs a value, "null", "object", or the name of the error it threw.
    private const string Probe = """
        function probe(fn) {
            try {
                var v = fn();
                return v === null ? 'null' : typeof v === 'object' ? 'object' : String(v);
            } catch (e) {
                return e.name;
            }
        }
        """;

    private const string ChildProbes = """
        var r = [
            probe(function () { return parent.document.title; }),
            probe(function () { return top.document.body.innerHTML; }),
            probe(function () { return frameElement; }),
            probe(function () { return parent.location.href; }),
            probe(function () { return parent.localStorage; }),
            probe(function () { parent.stolen = 1; return 'set'; }),
            probe(function () { return Object.getPrototypeOf(parent); }),
            probe(function () { return Object.keys(parent).indexOf('document'); }),
            probe(function () { return typeof parent.postMessage; }),
        ];
        document.documentElement.setAttribute('data-r', r.join(','));
        """;

    private const string ParentProbes = """
        var w = frame.contentWindow;
        log([
            probe(function () { return frame.contentDocument; }),
            probe(function () { return w.document.title; }),
            probe(function () { return w.location.href; }),
            probe(function () { return w.eval('1'); }),
            probe(function () { w.injected = 1; return 'set'; }),
            probe(function () { Object.defineProperty(w, 'x', { value: 1 }); return 'defined'; }),
            probe(function () { return Object.getPrototypeOf(w); }),
            probe(function () { return 'document' in w; }),
            probe(function () { return w === frame.contentWindow && w.self === w && w.window === w; }),
            probe(function () { return w.closed + ':' + w.length; }),
            probe(function () { return typeof w.postMessage; }),
            probe(function () { return document.named.document.title; }),
            probe(function () { return Object.create(w).document; }),
            probe(function () { return Reflect.get(w, 'document'); }),
            probe(function () { return Object.getOwnPropertyDescriptor(w, 'document'); }),
            probe(function () { return w.__proto__; }),
            probe(function () { return w[0]; }),
            probe(function () { try { w.location = 'http://['; return 'no-error'; } catch (e) { return e.constructor === DOMException; } }),
        ].join(','));
        """;

    [SpecFact]
    [Spec(Html, CrossOrigin, CrossOriginSection)]
    public async Task A_cross_origin_frame_and_its_parent_cannot_reach_each_other()
    {
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, $"<title>child-secret</title><script>{Probe}{ChildProbes}</script>"));
        await using var parentServer = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(parentServer.BaseUrl + "/");
        var frame = LoadFrame(page, child.BaseUrl + "/child.html");

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal(
            "null,SecurityError,SecurityError,SecurityError,SecurityError,SecurityError,null,SecurityError,true,false:0,function,SecurityError,"
            + "SecurityError,SecurityError,SecurityError,SecurityError,SecurityError,true");
        ChildResult(frame).Should().Be("SecurityError,SecurityError,null,SecurityError,SecurityError,SecurityError,null,-1,function");
    }

    [SpecFact]
    [Spec(Html, CrossOrigin, CrossOriginSection)]
    public async Task A_same_origin_frame_and_its_parent_reach_each_other()
    {
        await using var server = await LocalServer.Start(ctx => WriteHtml(ctx, $"<title>child-title</title><script>{Probe}{ChildProbes}</script>"));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        var frame = LoadFrame(page, server.BaseUrl + "/child.html");

        await page.PumpUntilLogged(1);

        page.Log[0].Should().StartWith("object,child-title,");
        var child = ChildResult(frame)!.Split(',');
        child[0].Should().Be("parent-title");
        child[1].Should().StartWith("<iframe");
        child[2].Should().Be("object");
    }

    [SpecFact]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/nav-history-apis.html#dom-location-href", "7.2.4 The Location interface")]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/browsing-the-web.html#navigate", "7.4.2.2 Beginning navigation")]
    public async Task A_parent_navigates_a_cross_origin_frame_to_urls_of_its_own_base_without_a_navigate_event_there()
    {
        await using var parentServer = await LocalServer.Start(_ => { });
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, """
            <script>
            navigation.onnavigate = function (e) { parent.postMessage('navigate:' + e.destination.url, '*'); };
            </script>
            """));
        using var page = new LoopbackPage(parentServer.BaseUrl + "/dir/");
        page.Run("addEventListener('message', function (e) { log(e.data); });");
        var frame = LoadFrame(page, child.BaseUrl + "/child.html", """
            if (window.navigated) { return; }
            window.navigated = true;
            var w = frame.contentWindow;
            w.location.href = 'href.html';
            w.location = '/assigned.html';
            w.location.replace('replace.html');
            log('navigated');
            """);

        await page.PumpUntil(() => IFrameBinding.TryGetContext(frame)?.DocumentUrl == parentServer.BaseUrl + "/dir/replace.html");
        await page.PumpFor(50);

        page.Log.Should().Equal("navigated");
    }

    [SpecFact]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/structured-data.html#structuredserializeinternal", "2.7.3 StructuredSerializeInternal")]
    public async Task A_cross_origin_window_resolves_as_a_plain_value_and_cannot_be_cloned()
    {
        await using var parentServer = await LocalServer.Start(_ => { });
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, "<p>child</p>"));
        using var page = new LoopbackPage(parentServer.BaseUrl + "/");
        LoadFrame(page, child.BaseUrl + "/child.html", """
            var w = frame.contentWindow;
            var r = [
                probe(function () { structuredClone(w); return 'cloned'; }),
                probe(function () { postMessage(w, '*'); return 'posted'; }),
                probe(function () { w.postMessage(w, '*'); return 'posted'; }),
            ];
            Promise.resolve(w).then(function (v) {
                r.push(v === w);
                return (async function () { return await w; })();
            }).then(function (v) {
                r.push(v === w);
                log(r.join(','));
            }, function (e) {
                log(r.join(',') + ',' + e.name);
            });
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("DataCloneError,DataCloneError,DataCloneError,true,true");
    }

    // Host code runs with no script on the stack, so nothing ambient names the caller.
    [SpecFact]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/browsing-the-web.html#navigate-to-a-javascript:-url", "7.4.2.3.3")]
    public async Task A_cross_origin_location_set_with_no_running_script_does_not_run_a_javascript_url()
    {
        await using var parentServer = await LocalServer.Start(_ => { });
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, "<p>child</p>"));
        using var page = new LoopbackPage(parentServer.BaseUrl + "/");
        var frame = LoadFrame(page, child.BaseUrl + "/child.html", "window.w = frame.contentWindow; log('loaded');");
        await page.PumpUntilLogged(1);
        var location = WindowBinding.ActiveRealm(page.Document)!.GlobalObject.Get("w").AsObject.Get("location").AsObject;

        location.Set("href", Js.Runtime.JsValue.String("javascript:document.documentElement.setAttribute('data-r', 'ran')"));
        await page.PumpFor(200);

        ChildResult(frame).Should().BeNull();
    }

    [SpecFact]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-window-postmessage", "9.3.3 Posting messages")]
    public async Task A_parent_posts_to_a_cross_origin_frame_with_its_own_origin()
    {
        await using var parentServer = await LocalServer.Start(_ => { });
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, """
            <script>
            onmessage = function (e) {
                document.documentElement.setAttribute('data-r', e.data + '|' + e.origin + '|' + (e.source === parent));
            };
            </script>
            """));
        using var page = new LoopbackPage(parentServer.BaseUrl + "/");
        var frame = LoadFrame(page, child.BaseUrl + "/child.html", """
            frame.contentWindow.postMessage('hi', '*');
            frame.contentWindow.postMessage('wrong-target', 'https://elsewhere.test');
            log('posted');
            """);

        await page.PumpUntilLogged(1);
        await page.PumpUntil(() => ChildResult(frame) is not null);

        ChildResult(frame).Should().Be("hi|" + parentServer.BaseUrl + "|true");
    }

    // Sets the parent's title, adds an iframe, and runs onLoad (default: the
    // parent probes) once it loads.
    [SpecFact]
    [Spec(Html, "https://html.spec.whatwg.org/multipage/nav-history-apis.html#windowproxy-getownproperty", "7.2.3.3 [[GetOwnProperty]] ( P )")]
    public async Task Indexed_access_on_a_cross_origin_window_returns_the_cross_origin_view_of_its_child()
    {
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, ctx.Request.Url!.AbsolutePath == "/grand.html"
            ? "<title>grand-secret</title>"
            : "<iframe src=\"/grand.html\"></iframe>"));
        await using var parentServer = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(parentServer.BaseUrl + "/");
        LoadFrame(page, child.BaseUrl + "/child.html", """
            var w = frame.contentWindow;
            log([
                probe(function () { return w.length; }),
                probe(function () { return w[0] === w.frames[0] && w[0] === w.frames['0']; }),
                probe(function () { return w[0] === frame.contentDocument; }),
                probe(function () { return w[0].document; }),
                probe(function () { return Object.getPrototypeOf(w[0]); }),
                probe(function () { return w[0].parent === w; }),
                probe(function () { return Object.getOwnPropertyDescriptor(w, '0').value === w[0]; }),
                probe(function () { return Object.getOwnPropertyNames(w).indexOf('0'); }),
                probe(function () { return w[1]; }),
            ].join(','));
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("1,true,false,SecurityError,null,true,true,0,SecurityError");
    }

    [TestMethod]
    public async Task A_canceled_host_stops_a_frame_document_script_without_reporting_an_error()
    {
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx, "<script>while (true) {}</script>"));
        using var abort = new CancellationTokenSource();
        using var page = new LoopbackPage(child.BaseUrl + "/", abortToken: abort.Token);
        page.Run($"var f = document.createElement('iframe'); f.src = '{child.BaseUrl}/child.html'; document.body.appendChild(f);");
        await page.Session.WhenFrameFetchesSettle();
        abort.Cancel();

        var pump = () =>
        {
            while (page.Session.PumpOnce())
            {
            }
        };

        pump.Should().Throw<OperationCanceledException>();
        page.Errors.Should().BeEmpty();
    }

    private static Element LoadFrame(LoopbackPage page, string src, string? onLoad = null)
    {
        page.Run($$"""
            {{Probe}}
            document.title = 'parent-title';
            var frame = document.createElement('iframe');
            frame.name = 'named';
            document.body.appendChild(frame);
            frame.onload = function () { {{onLoad ?? ParentProbes}} };
            frame.src = {{System.Text.Json.JsonSerializer.Serialize(src)}};
            """);
        return page.Document.GetElementsByTagName("iframe").Single();
    }

    private static string? ChildResult(Element frame) =>
        IFrameBinding.TryGetContext(frame)?.Document.DocumentElement?.GetAttribute("data-r");

    private static void WriteHtml(System.Net.HttpListenerContext ctx, string body)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + body + "</body></html>");
        ctx.Response.ContentType = "text/html";
        ctx.Response.OutputStream.Write(bytes);
    }
}
