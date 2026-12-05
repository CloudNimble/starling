// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary><c>AbortController</c> and <c>AbortSignal</c> (DOM Standard §3.1).</summary>
[TestClass]
public sealed class AbortSignalTests
{
    private const string Dom = "dom";
    private const string ControllerUrl = "https://dom.spec.whatwg.org/#interface-abortcontroller";
    private const string ControllerSection = "Interface AbortController";
    private const string SignalUrl = "https://dom.spec.whatwg.org/#interface-AbortSignal";
    private const string SignalSection = "Interface AbortSignal";

    [SpecFact]
    [Spec(Dom, ControllerUrl, ControllerSection)]
    public void A_window_without_an_http_client_has_abort_interfaces()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            var c = new AbortController();
            globalThis.result = [typeof AbortController, typeof AbortSignal,
                c.signal instanceof AbortSignal, c.signal instanceof EventTarget,
                Object.prototype.toString.call(c.signal), Object.prototype.toString.call(c)].join(',');
            """);

        runtime.GetGlobal("result").AsString.Should().Be("function,function,true,true,[object AbortSignal],[object AbortController]");
    }

    [SpecFact]
    [Spec(Dom, SignalUrl, SignalSection)]
    public void Signal_statics_and_members_follow_web_idl()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            function name(f) { try { f(); return 'none'; } catch (e) { return e instanceof Error || e instanceof DOMException ? e.name : 'value:' + e; } }
            var aborted = AbortSignal.abort();
            var withReason = AbortSignal.abort(42);
            var c = new AbortController();
            var any = AbortSignal.any([c.signal, new AbortController().signal]);
            var already = AbortSignal.any([new AbortController().signal, withReason]);
            c.abort('why');
            globalThis.result = [
                aborted.aborted, aborted.reason.name, aborted.reason instanceof DOMException,
                withReason.reason, name(function () { withReason.throwIfAborted(); }),
                any.aborted, any.reason, already.reason,
                name(function () { new AbortSignal(); }),
                name(function () { AbortController(); }),
                name(function () { AbortSignal.any([{}]); }),
                name(function () { AbortSignal.any(1); }),
                name(function () { AbortSignal.timeout(-1); }),
                Object.getPrototypeOf(AbortSignal) === EventTarget,
                AbortSignal.any.length, AbortSignal.timeout.length, AbortSignal.abort.length,
                typeof Object.getOwnPropertyDescriptor(AbortSignal.prototype, 'onabort').get,
                Object.prototype.toString.call(AbortSignal.prototype)].join(',');
            """);

        runtime.GetGlobal("result").AsString.Should().Be(
            "true,AbortError,true,42,value:42,true,why,42,TypeError,TypeError,TypeError,TypeError,TypeError,true,1,1,0,function,[object AbortSignal]");
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#create-a-dependent-abort-signal", "create a dependent abort signal")]
    public void Deeply_nested_any_signals_abort_without_recursion()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            var c = new AbortController();
            var s = c.signal;
            for (var i = 0; i < 100000; i++) { s = AbortSignal.any([s]); }
            var fired = false;
            s.onabort = function () { fired = true; };
            c.abort();
            globalThis.result = s.aborted + ',' + fired;
            """);

        runtime.GetGlobal("result").AsString.Should().Be("true,true");
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#abortsignal-dependent-signals", "dependent signals")]
    [DataRow("AbortSignal.any([c.signal])")]
    [DataRow("new Request('http://localhost/x', { signal: c.signal }).signal")]
    public void Dropped_dependents_of_a_long_lived_signal_are_released(string dependent)
    {
        var runtime = NewWindowWithFetch(out var http);
        using var client = http;

        FetchTests.Eval(runtime, $$"""
            var c = new AbortController();
            for (var i = 0; i < 100000; i++) { {{dependent}}; }
            """);
        CollectGarbage();

        var source = ((AbortControllerObject)runtime.GetGlobal("c").AsObject).Signal;
        source.TrackedDependentCount.Should().BeLessThan(100);
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#abortsignal-dependent-signals", "dependent signals")]
    public void A_dropped_dependent_with_an_abort_listener_still_aborts()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            var c = new AbortController();
            var log = [];
            (function () {
              AbortSignal.any([c.signal]).addEventListener('abort', function (e) { log.push(e.target.reason); });
              AbortSignal.any([c.signal]).onabort = function (e) { log.push('handler'); };
            })();
            """);
        CollectGarbage();
        FetchTests.Eval(runtime, "c.abort('stop'); globalThis.result = log.join();");

        runtime.GetGlobal("result").AsString.Should().Be("stop,handler");
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#add-an-event-listener", "add an event listener")]
    public void A_listener_signal_removes_the_listener_on_abort()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            function name(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var log = [];
            var t = new EventTarget();
            var c = new AbortController();
            t.addEventListener('x', function () { log.push('a'); }, { signal: c.signal });
            t.addEventListener('x', function () { log.push('b'); }, { signal: AbortSignal.abort() });
            t.dispatchEvent(new Event('x'));
            c.abort();
            t.dispatchEvent(new Event('x'));
            var again = function () { log.push('c'); };
            t.addEventListener('x', again, { signal: c.signal });
            t.dispatchEvent(new Event('x'));
            globalThis.result = [log.join(''),
                name(function () { t.addEventListener('x', again, { signal: null }); }),
                name(function () { t.addEventListener('x', again, { signal: {} }); })].join(',');
            """);

        runtime.GetGlobal("result").AsString.Should().Be("a,TypeError,TypeError");
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#add-an-event-listener", "add an event listener")]
    public void A_signal_leaves_a_listener_added_again_after_removal_in_place()
    {
        var runtime = NewWindow();

        FetchTests.Eval(runtime, """
            var log = [];
            var t = new EventTarget();
            var c = new AbortController();
            var f = function () { log.push('f'); };
            t.addEventListener('x', f, { signal: c.signal });
            t.removeEventListener('x', f);
            t.addEventListener('x', f);
            c.abort();
            t.dispatchEvent(new Event('x'));
            globalThis.result = log.join('');
            """);

        runtime.GetGlobal("result").AsString.Should().Be("f");
    }

    [SpecFact]
    [Spec(Dom, "https://dom.spec.whatwg.org/#dom-abortsignal-timeout", "AbortSignal.timeout")]
    public async Task Timeout_aborts_with_a_TimeoutError()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var s = AbortSignal.timeout(10);
            log(s.aborted);
            s.onabort = function () { log(s.reason.name); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("false", "TimeoutError");
    }

    private static JsRuntime NewWindowWithFetch(out StarlingHttpClient http)
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("http://localhost/"), new WindowInstallOptions());
        http = new StarlingHttpClient();
        FetchBinding.Install(runtime, http, doc);
        return runtime;
    }

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static JsRuntime NewWindow()
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("http://localhost/"), new WindowInstallOptions());
        return runtime;
    }
}
