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
        env.Runtime.GetGlobal("all").AsString.Should().Contain("X-Token: abc");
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
