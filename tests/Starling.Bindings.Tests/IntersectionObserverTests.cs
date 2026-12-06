using AwesomeAssertions;
using Starling.Bindings.Observers;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Bindings.Tests;

/// <summary>
/// B5-4 — IntersectionObserver tests. Covers the constructable / observable /
/// disconnectable JS surface, plus entry delivery off a layout snapshot: an
/// initial notification per observed target, threshold-gated
/// <c>isIntersecting</c>, and idempotent re-delivery.
/// </summary>
[TestClass]
public sealed class IntersectionObserverTests
{
    [TestMethod]
    public void Constructor_is_installed_globally_with_correct_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = typeof IntersectionObserver;")
            .AsString.Should().Be("function");
        Eval(runtime, "result = IntersectionObserver.name;")
            .AsString.Should().Be("IntersectionObserver");
    }

    [TestMethod]
    public void Constructor_requires_callable_argument()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            try { new IntersectionObserver(); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");

        Eval(runtime, """
            try { new IntersectionObserver(123); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Constructor_accepts_callback_and_default_options()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var io = new IntersectionObserver(function () {});
            result = io.constructor.name + '/' + io.rootMargin + '/' + io.thresholds.length;
        """).AsString.Should().Be("IntersectionObserver/0px 0px 0px 0px/1");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-dictionary", "Convert constructor arguments in order")]
    public void Constructor_validates_callback_before_reading_options()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var marker = {}, reads = 0, first, second, third;
            var options = { get threshold() { reads++; throw marker; } };
            try { new IntersectionObserver({}, options); } catch (e) { first = e; }
            try { new IntersectionObserver(() => {}, options); } catch (e) { second = e; }
            var target = new Proxy(function() {}, { get(t, key) { if (key === 'prototype') throw marker; return t[key]; } });
            try { Reflect.construct(IntersectionObserver, [() => {}, { threshold: 2 }], target); } catch (e) { third = e; }
            result = first instanceof TypeError && second === marker && reads === 1 && third === marker;
        """).AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Threshold_out_of_range_throws_range_error()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            try { new IntersectionObserver(function () {}, { threshold: 1.5 }); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("RangeError");
    }

    [TestMethod]
    public void Observe_requires_element_target()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var io = new IntersectionObserver(function () {});
            try { io.observe({}); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Observe_and_unobserve_succeed()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var io = new IntersectionObserver(function () {});
            var el = document.createElement('div');
            document.body.appendChild(el);
            io.observe(el);
            io.unobserve(el);
            io.disconnect();
            io.disconnect();
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Take_records_returns_empty_array()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var io = new IntersectionObserver(function () {});
            var r = io.takeRecords();
            result = Array.isArray(r) && r.length === 0 ? 'ok' : 'fail';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Threshold_array_is_parsed_and_exposed()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var io = new IntersectionObserver(function () {}, { threshold: [0, 0.5, 1] });
            result = io.thresholds.length + ':' + io.thresholds[1];
        """).AsString.Should().Be("3:0.5");
    }

    [TestMethod]
    public void Observe_delivers_intersecting_for_in_view_and_not_for_below_fold()
    {
        var (runtime, _, _) = BuildLaidOutEnv();

        Eval(runtime, """
            globalThis.calls = [];
            var a = document.getElementById('a');
            var b = document.getElementById('b');
            var io = new IntersectionObserver(function (entries) {
                for (const e of entries)
                    calls.push((e.target === a ? 'a' : 'b') + ':' + e.isIntersecting);
            }, { threshold: 0 });
            io.observe(a);
            io.observe(b);
        """);
        IntersectionObserverBinding.RunPending(runtime, 0);

        // a (y 100) is inside the 800-tall viewport; b (y 2000) is below it.
        Eval(runtime, "result = calls.slice().sort().join(',');")
            .AsString.Should().Be("a:true,b:false");
    }

    [TestMethod]
    public void Scrolling_the_viewport_reveals_a_below_fold_target()
    {
        var (runtime, host, elements) = BuildLaidOutEnv();

        Eval(runtime, """
            globalThis.calls = [];
            var a = document.getElementById('a');
            var b = document.getElementById('b');
            var io = new IntersectionObserver(function (entries) {
                for (const e of entries)
                    calls.push((e.target === a ? 'a' : 'b') + ':' + e.isIntersecting);
            }, { threshold: 0 });
            io.observe(a);
            io.observe(b);
        """);
        IntersectionObserverBinding.RunPending(runtime, 0);
        Eval(runtime, "calls.length = 0;");

        // A 1800px document scroll moves both client rects up.
        host.Scroll(elements, 1800);
        IntersectionObserverBinding.HasPending(runtime).Should().BeTrue();
        IntersectionObserverBinding.RunPending(runtime, 16).Should().BeTrue();

        Eval(runtime, "result = calls.slice().sort().join(',');")
            .AsString.Should().Be("a:false,b:true");
    }

    // ---- delivery off a layout snapshot ------------------------------------

    [TestMethod]
    public void Observe_delivers_initial_intersecting_entry_for_in_viewport_target()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(10, 10, 40, 40); // fully inside 100x100
        var (runtime, _) = BuildEnv(host, 100, 100);

        IntersectionObserverBinding.HasPending(runtime).Should().BeFalse("no observer yet");
        SetupObserver(runtime, threshold: "0");
        IntersectionObserverBinding.HasPending(runtime).Should().BeTrue("an observed target awaits its initial report");

        IntersectionObserverBinding.RunPending(runtime, 0).Should().BeTrue();

        // isIntersecting, ratio, target identity, observer identity.
        ReadLog(runtime).Should().Be("true,1.00,true,true");
    }

    [TestMethod]
    public void Below_viewport_target_reports_not_intersecting()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(0, 200, 40, 40); // below a 100-tall viewport
        var (runtime, _) = BuildEnv(host, 100, 100);

        SetupObserver(runtime, threshold: "0");
        IntersectionObserverBinding.RunPending(runtime, 0);

        ReadLog(runtime).Should().Be("false,0.00,true,true");
    }

    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#intersection-observer-entry", "3.3")]
    [SpecFact]
    public void Entry_rects_are_DOMRectReadOnly_objects()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(10, 10, 40, 40);
        var (runtime, _) = BuildEnv(host, 100, 100);
        Eval(runtime, """
            window.__log = [];
            var el = document.createElement('div');
            el.id = 't';
            document.body.appendChild(el);
            function rect(r) {
                return (r instanceof DOMRectReadOnly && !(r instanceof DOMRect)) + ':' + [r.x, r.y, r.width, r.height].join(',');
            }
            new IntersectionObserver(function (entries) {
                var e = entries[0];
                window.__log.push([rect(e.boundingClientRect), rect(e.intersectionRect), rect(e.rootBounds), e.time].join(' '));
            }).observe(el);
        """);

        IntersectionObserverBinding.RunPending(runtime, 42);

        ReadLog(runtime).Should().Be("true:10,10,40,40 true:10,10,40,40 true:0,0,100,100 42");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#update-intersection-observations-algo", "3.2.8")]
    public void Thresholds_decide_when_entries_queue_and_isIntersecting_follows_the_geometry()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(0, 90, 40, 40); // 10 of 40px visible: ratio 0.25
        var (runtime, _) = BuildEnv(host, 100, 100);

        SetupObserver(runtime, threshold: "[0.5, 0]");
        IntersectionObserverBinding.RunPending(runtime, 0);
        host.Move("t", new ViewportRect(0, 80, 40, 40)); // ratio 0.5: crosses 0.5
        IntersectionObserverBinding.RunPending(runtime, 0);
        host.Move("t", new ViewportRect(0, 70, 40, 40)); // ratio 0.75: same threshold index
        IntersectionObserverBinding.RunPending(runtime, 0);

        Eval(runtime, "result = io.thresholds.join(',');").AsString.Should().Be("0,0.5");
        ReadLog(runtime).Should().Be("true,0.25,true,true|true,0.50,true,true");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#update-intersection-observations-algo", "3.2.8")]
    public void A_zero_area_target_on_the_viewport_edge_is_intersecting()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(10, 100, 40, 0); // touches the bottom edge of a 100-tall viewport
        var (runtime, _) = BuildEnv(host, 100, 100);

        SetupObserver(runtime, threshold: "0");
        IntersectionObserverBinding.RunPending(runtime, 0);

        ReadLog(runtime).Should().Be("true,1.00,true,true");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#dom-intersectionobserverinit-rootmargin", "2.2")]
    public void Root_margin_grows_the_root_and_serializes_four_sides()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(0, 120, 40, 40); // 20px below a 100-tall viewport
        var (runtime, _) = BuildEnv(host, 100, 100);
        Eval(runtime, """
            window.__log = [];
            var el = document.createElement('div');
            el.id = 't';
            document.body.appendChild(el);
            var io = new IntersectionObserver(function (entries) {
                var e = entries[0];
                window.__log.push(e.isIntersecting + ' ' + [e.rootBounds.y, e.rootBounds.height].join(','));
            }, { rootMargin: '0px 0px 50%' });
            io.observe(el);
            function margin(text) {
                try { return new IntersectionObserver(function () {}, { rootMargin: text }).rootMargin; }
                catch (e) { return e.name; }
            }
            result = [io.rootMargin, margin('10px'), margin('5% 1in'), margin('10'), margin('1em'), margin('1px 2px 3px 4px 5px')].join('|');
        """).AsString.Should().Be("0px 0px 50% 0px|10px 10px 10px 10px|5% 96px 5% 96px|SyntaxError|SyntaxError|SyntaxError");

        IntersectionObserverBinding.RunPending(runtime, 0);

        // The 50% bottom margin extends the 100px root to 150px, which reaches the target.
        ReadLog(runtime).Should().Be("true 0,150");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#dom-intersectionobserver-root", "2.2")]
    public void Root_accepts_an_element_or_a_document_and_rejects_other_objects()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var el = document.createElement('div');
            function root(value) {
                try { var r = new IntersectionObserver(function () {}, { root: value }).root; return r === null ? 'null' : r === document ? 'document' : r === el ? 'element' : 'other'; }
                catch (e) { return e.name; }
            }
            result = [root(undefined), root(null), root(el), root(document), root({})].join(',');
        """).AsString.Should().Be("null,null,element,document,TypeError");
    }

    [TestMethod]
    public void Delivery_is_idempotent_until_state_changes()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(10, 10, 40, 40);
        var (runtime, _) = BuildEnv(host, 100, 100);

        SetupObserver(runtime, threshold: "0");
        IntersectionObserverBinding.RunPending(runtime, 0).Should().BeTrue();
        // Layout is unchanged, so there is nothing new to deliver.
        IntersectionObserverBinding.HasPending(runtime).Should().BeFalse();
        IntersectionObserverBinding.RunPending(runtime, 0).Should().BeFalse();

        Eval(runtime, "result = String(window.__log.length);").AsString.Should().Be("1");
    }

    [TestMethod]
    public void Disconnect_before_delivery_suppresses_the_callback()
    {
        var host = new FakeLayoutHost();
        host.Rects["t"] = new ViewportRect(10, 10, 40, 40);
        var (runtime, _) = BuildEnv(host, 100, 100);

        SetupObserver(runtime, threshold: "0");
        Eval(runtime, "io.disconnect();");
        IntersectionObserverBinding.HasPending(runtime).Should().BeFalse();
        IntersectionObserverBinding.RunPending(runtime, 0).Should().BeFalse();
        Eval(runtime, "result = String(window.__log.length);").AsString.Should().Be("0");
    }

    /// <summary>Creates <c>window.__log</c>, a target <c>#t</c> appended to the
    /// body, and an observer that records each entry as
    /// <c>isIntersecting,ratio,targetMatch,observerMatch</c>.</summary>
    private static void SetupObserver(JsRuntime runtime, string threshold)
    {
        Eval(runtime, $$"""
            window.__log = [];
            var el = document.createElement('div');
            el.id = 't';
            document.body.appendChild(el);
            var io = new IntersectionObserver(function (entries, obs) {
                for (var i = 0; i < entries.length; i++) {
                    var e = entries[i];
                    window.__log.push(
                        e.isIntersecting + ',' + e.intersectionRatio.toFixed(2)
                        + ',' + (e.target === el) + ',' + (obs === io));
                }
            }, { threshold: {{threshold}} });
            io.observe(el);
        """);
    }

    private static string ReadLog(JsRuntime runtime)
        => Eval(runtime, "result = window.__log.join('|');").AsString;

    private static (JsRuntime, Document) BuildEnv(
        ILayoutHost? layoutHost = null, double viewportWidth = 0, double viewportHeight = 0)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"), new WindowInstallOptions(
            InnerWidth: viewportWidth, InnerHeight: viewportHeight, LayoutHost: layoutHost));
        return (runtime, doc);
    }

    // A document with two targets and a fake layout host: 'a' sits in the
    // initial 1000x800 viewport, 'b' is 2000px down (below the fold).
    private static (JsRuntime, FakeLayoutHost, Element[]) BuildLaidOutEnv()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var a = doc.CreateElement("div");
        a.SetAttribute("id", "a");
        var b = doc.CreateElement("div");
        b.SetAttribute("id", "b");
        body.AppendChild(a);
        body.AppendChild(b);

        var host = new FakeLayoutHost(new Dictionary<Element, ViewportRect>
        {
            [a] = new ViewportRect(0, 100, 200, 50),
            [b] = new ViewportRect(0, 2000, 200, 50),
        });
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"),
            new WindowInstallOptions(InnerWidth: 1000, InnerHeight: 800, LayoutHost: host));
        return (runtime, host, [a, b]);
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }

    /// <summary>Layout host backed by a map of element → client rect.
    /// Entries can be seeded by Element (constructor) or by element id
    /// (<see cref="Rects"/>). Elements without an entry report "not laid out".
    /// Moving a rect bumps <see cref="GeometryVersion"/>, as a scroll does.</summary>
    private sealed class FakeLayoutHost : ILayoutHost
    {
        private readonly Dictionary<Element, ViewportRect> _byElement;
        private long _version;
        public readonly Dictionary<string, ViewportRect> Rects = new();

        public FakeLayoutHost() => _byElement = new();
        public FakeLayoutHost(Dictionary<Element, ViewportRect> rects) => _byElement = rects;

        public GeometryVersion GeometryVersion => new(0, _version);

        public void Move(string id, ViewportRect rect)
        {
            Rects[id] = rect;
            _version++;
        }

        public void Scroll(Element[] elements, double dy)
        {
            foreach (var element in elements)
            {
                var r = _byElement[element];
                _byElement[element] = r with { Y = r.Y - dy };
            }

            _version++;
        }

        public bool TryGetBoundingClientRect(Element element, out ViewportRect rect)
        {
            if (_byElement.TryGetValue(element, out rect))
            {
                return true;
            }

            return Rects.TryGetValue(element.Id, out rect);
        }

        public bool TryGetOffsetMetrics(Element element, out OffsetMetrics metrics)
        {
            metrics = default;
            return false;
        }

        public string GetComputedProperty(Element element, string propertyName) => string.Empty;

        public bool MatchMedia(string query) => false;
    }
}
