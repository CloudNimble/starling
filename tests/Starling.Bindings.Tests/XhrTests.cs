using System.Text;
using AwesomeAssertions;
using Starling.Js.Runtime;
namespace Starling.Bindings.Tests;

/// <summary>B5-3 XHR tests. Shares <see cref="LocalServer"/> fixture with
/// FetchTests.</summary>
[TestClass]
public sealed class XhrTests
{
    [TestMethod]
    public async Task Xhr_get_round_trip_via_onreadystatechange()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 200;
            using var w = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false));
            w.Write("hello");
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.body = null;
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/foo');
            globalThis.states = [];
            x.onreadystatechange = function() {{ states.push(x.readyState); if (x.readyState === 4) globalThis.body = x.responseText; }};
            x.send();
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("body").IsString);
        env.Runtime.GetGlobal("body").AsString.Should().Be("hello");
        FetchTests.Eval(env.Runtime, "globalThis.sequence = states.join(',');");
        env.Runtime.GetGlobal("sequence").AsString.Should().Be("2,3,4");
    }

    [TestMethod]
    public async Task Xhr_exposes_status_and_headers()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 201;
            ctx.Response.StatusDescription = "Created";
            ctx.Response.Headers["X-Token"] = "abc";
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.responseStatus = null; globalThis.token = null; globalThis.all = null;
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/created');
            x.onload = function() {{
                globalThis.responseStatus = x.status;
                globalThis.token = x.getResponseHeader('x-token');
                globalThis.all = x.getAllResponseHeaders();
            }};
            x.send();
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("responseStatus").IsNumber);
        env.Runtime.GetGlobal("responseStatus").AsNumber.Should().Be(201);
        env.Runtime.GetGlobal("token").AsString.Should().Be("abc");
        env.Runtime.GetGlobal("all").AsString.Should().Contain("x-token: abc\r\n");
    }

    [TestMethod]
    public async Task Xhr_abort_fires_abort_event_and_sets_readyState_done()
    {
        var hold = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await hold.Task.ConfigureAwait(false);
            ctx.Response.StatusCode = 200;
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.aborted = false; globalThis.finalState = null;
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/slow');
            x.onabort = function() {{ globalThis.aborted = true; globalThis.finalState = x.readyState; }};
            x.send();
            x.abort();
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("aborted").AsBool);
        hold.TrySetResult();
        env.Runtime.GetGlobal("aborted").AsBool.Should().BeTrue();
        env.Runtime.GetGlobal("finalState").AsNumber.Should().Be(4);
    }

    [TestMethod]
    public void Xhr_constants_present_on_constructor_and_instance()
    {
        var env = FetchTests.NewEnv("http://127.0.0.1/");
        FetchTests.Eval(env.Runtime, @"
            globalThis.cd = XMLHttpRequest.DONE;
            globalThis.id = (new XMLHttpRequest()).DONE;
        ");
        env.Runtime.GetGlobal("cd").AsNumber.Should().Be(4);
        env.Runtime.GetGlobal("id").AsNumber.Should().Be(4);
    }

    [TestMethod]
    public void Standalone_xhr_can_open_a_request_without_window()
    {
        var runtime = new JsRuntime();
        XhrBinding.Install(runtime, new Net.StarlingHttpClient(), new Dom.Document());
        FetchTests.Eval(runtime, """
            var x = new XMLHttpRequest();
            x.open('GET', 'https://example.test');
            globalThis.opened = x.readyState === x.OPENED && typeof EventTarget === 'undefined';
            globalThis.scoped = !('onload' in globalThis) && !('onmessage' in globalThis);
            globalThis.constants = [XMLHttpRequest, XMLHttpRequest.prototype].every(target =>
                ['UNSENT','OPENED','HEADERS_RECEIVED','LOADING','DONE'].every((name, index) => {
                    const d = Object.getOwnPropertyDescriptor(target, name);
                    return d.value === index && d.enumerable && !d.writable && !d.configurable;
                }));
            """);
        runtime.GetGlobal("opened").AsBool.Should().BeTrue();
        runtime.GetGlobal("scoped").AsBool.Should().BeTrue();
        runtime.GetGlobal("constants").AsBool.Should().BeTrue();
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#js-DOMString")]
    public void Xhr_open_and_responseType_convert_objects_with_their_toString()
    {
        var env = FetchTests.NewEnv("http://127.0.0.1/");
        FetchTests.Eval(env.Runtime, """
            function s(text) { return { toString() { return text; } }; }
            var x = new XMLHttpRequest();
            x.open(s('GET'), s('/foo'));
            x.responseType = s('text');
            globalThis.opened = x.readyState === 1 && x.responseType === 'text';
            """);
        env.Runtime.GetGlobal("opened").AsBool.Should().BeTrue();
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("xhr", "https://xhr.spec.whatwg.org/#handle-response-end-of-body", "3.6.1")]
    public async Task Xhr_download_fires_progress_events_with_the_received_and_total_lengths()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength64 = 5;
            using var w = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false));
            w.Write("hello");
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.log = [];
            globalThis.done = false;
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/p');
            function record(e) {{
                log.push(e.type + ':' + (e instanceof ProgressEvent) + ':' + e.isTrusted + ':' + e.lengthComputable + ':' + e.loaded + ':' + e.total + ':' + x.readyState);
            }}
            ['loadstart', 'progress', 'load', 'loadend'].forEach(t => x.addEventListener(t, record));
            x.onloadend = () => {{ done = true; }};
            x.send();
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("done").AsBool);
        FetchTests.Eval(env.Runtime, "globalThis.joined = log.join(' ');");
        env.Runtime.GetGlobal("joined").AsString.Should().Be(
            "loadstart:true:true:false:0:0:1 progress:true:true:true:5:5:3 load:true:true:true:5:5:4 loadend:true:true:true:5:5:4");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("xhr", "https://xhr.spec.whatwg.org/#the-send()-method", "3.5.6")]
    public async Task Xhr_upload_listeners_get_upload_progress_before_the_response()
    {
        await using var server = await LocalServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 200;
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.log = [];
            globalThis.done = false;
            var x = new XMLHttpRequest();
            x.open('POST', '{server.BaseUrl}/u');
            globalThis.same = x.upload === x.upload && x.upload instanceof XMLHttpRequestUpload
                && Object.getPrototypeOf(XMLHttpRequestUpload.prototype) === XMLHttpRequestEventTarget.prototype
                && Object.getPrototypeOf(XMLHttpRequest.prototype) === XMLHttpRequestEventTarget.prototype
                && Object.getPrototypeOf(XMLHttpRequestEventTarget.prototype) === EventTarget.prototype;
            ['loadstart', 'progress', 'load', 'loadend'].forEach(t =>
                x.upload.addEventListener(t, e => log.push('upload.' + t + ':' + e.loaded + '/' + e.total)));
            x.upload.onload = e => log.push('upload.onload:' + (e instanceof ProgressEvent));
            x.addEventListener('loadstart', () => log.push('loadstart'));
            x.addEventListener('load', () => log.push('load'));
            x.onloadend = () => {{ done = true; }};
            x.send('abcd');
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("done").AsBool);
        FetchTests.Eval(env.Runtime, "globalThis.joined = log.join(' ');");
        env.Runtime.GetGlobal("same").AsBool.Should().BeTrue();
        env.Runtime.GetGlobal("joined").AsString.Should().Be(
            "loadstart upload.loadstart:0/4 upload.progress:4/4 upload.load:4/4 upload.onload:true upload.loadend:4/4 load");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("xhr", "https://xhr.spec.whatwg.org/#the-abort()-method", "3.5.7")]
    public async Task Xhr_abort_fires_progress_events_and_ends_unsent()
    {
        var hold = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await hold.Task.ConfigureAwait(false);
            ctx.Response.StatusCode = 200;
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.log = [];
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/slow');
            x.onreadystatechange = () => log.push('rsc' + x.readyState);
            x.onabort = e => log.push('abort:' + (e instanceof ProgressEvent) + ':' + e.loaded + ':' + e.lengthComputable);
            x.onloadend = () => log.push('loadend');
            x.send();
            x.abort();
            log.push('after:' + x.readyState);
            var idle = new XMLHttpRequest();
            idle.open('GET', '{server.BaseUrl}/never');
            idle.onabort = () => log.push('idle-abort');
            idle.abort();
            globalThis.joined = log.join(' ');
        ");
        hold.TrySetResult();
        env.Runtime.GetGlobal("joined").AsString.Should().Be("rsc4 abort:true:0:false loadend after:0");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("xhr", "https://xhr.spec.whatwg.org/#the-timeout-attribute", "3.5.4")]
    public async Task Xhr_timeout_fires_timeout_and_loadend()
    {
        var hold = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await hold.Task.ConfigureAwait(false);
            ctx.Response.StatusCode = 200;
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        FetchTests.Eval(env.Runtime, $@"
            globalThis.log = [];
            globalThis.done = false;
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/slow');
            x.timeout = 50;
            log.push('timeout=' + x.timeout);
            x.ontimeout = e => log.push('timeout:' + (e instanceof ProgressEvent) + ':' + x.readyState + ':' + x.status);
            x.onloadend = () => {{ done = true; log.push('loadend'); }};
            x.send();
        ");
        await FetchTests.PumpUntil(env.Runtime, () => env.Runtime.GetGlobal("done").AsBool);
        hold.TrySetResult();
        FetchTests.Eval(env.Runtime, "globalThis.joined = log.join(' ');");
        env.Runtime.GetGlobal("joined").AsString.Should().Be("timeout=50 timeout:true:4:0 loadend");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("xhr", "https://xhr.spec.whatwg.org/#the-timeout-attribute", "3.5.4")]
    public async Task Xhr_timeout_counts_on_the_page_clock()
    {
        var hold = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await hold.Task.ConfigureAwait(false);
            ctx.Response.StatusCode = 200;
        });
        var env = FetchTests.NewEnv(server.BaseUrl);
        var loop = new Starling.Loop.WebEventLoop();
        TimersBinding.Install(env.Runtime, loop, "Window");
        FetchTests.Eval(env.Runtime, $@"
            globalThis.log = [];
            var x = new XMLHttpRequest();
            x.open('GET', '{server.BaseUrl}/slow');
            x.timeout = 1000;
            x.ontimeout = () => log.push('timeout');
            x.send();
            setTimeout(() => {{ x.timeout = 600; log.push('shortened'); }}, 500);
        ");

        loop.AdvanceBy(599);
        var beforeDue = env.Runtime.GetGlobal("log").AsObject.Get("length").AsNumber;
        loop.AdvanceBy(1);
        hold.TrySetResult();
        FetchTests.Eval(env.Runtime, "globalThis.joined = log.join(' ');");

        beforeDue.Should().Be(1);
        env.Runtime.GetGlobal("joined").AsString.Should().Be("shortened timeout");
    }

    [TestMethod]
    public void Xhr_sync_open_throws()
    {
        var env = FetchTests.NewEnv("http://127.0.0.1/");
        // try/catch isn't compiled yet (wp:M3-03) — assert at the host level.
        var ex = Assert.ThrowsExactly<JsThrow>(() => FetchTests.Eval(env.Runtime, @"
            var x = new XMLHttpRequest();
            x.open('GET', '/foo', false);
        "));
        var msg = JsValue.ToStringValue(ex.Value.AsObject.Get("message"));
        msg.Should().Contain("Synchronous");
    }
}
