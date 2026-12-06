using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Bindings.Observers;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Bindings.Tests;

/// <summary>
/// ResizeObserver tests: the JS surface, and delivery of observations from a
/// fake layout host through <see cref="ResizeObserverBinding.Update"/>.
/// </summary>
[TestClass]
public sealed class ResizeObserverTests
{
    [TestMethod]
    public void Constructor_is_installed_globally_with_correct_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = typeof ResizeObserver;")
            .AsString.Should().Be("function");
        Eval(runtime, "result = ResizeObserver.name;")
            .AsString.Should().Be("ResizeObserver");
    }

    [TestMethod]
    public void Constructor_requires_callable_argument()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            try { new ResizeObserver(); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");

        Eval(runtime, """
            try { new ResizeObserver(123); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Constructor_accepts_callback_and_instance_has_correct_constructor_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var ro = new ResizeObserver(function () {});
            result = ro.constructor.name;
        """).AsString.Should().Be("ResizeObserver");
    }

    [TestMethod]
    public void Observe_requires_element_target()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var ro = new ResizeObserver(function () {});
            try { ro.observe({}); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Observe_with_valid_box_option_succeeds()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var ro = new ResizeObserver(function () {});
            var el = document.createElement('div');
            document.body.appendChild(el);
            ro.observe(el, { box: 'border-box' });
            ro.observe(el, { box: 'content-box' });
            ro.observe(el, { box: 'device-pixel-content-box' });
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Observe_with_invalid_box_option_throws()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var ro = new ResizeObserver(function () {});
            var el = document.createElement('div');
            document.body.appendChild(el);
            try { ro.observe(el, { box: 'bogus' }); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Unobserve_and_disconnect_are_idempotent()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var ro = new ResizeObserver(function () {});
            var el = document.createElement('div');
            document.body.appendChild(el);
            ro.observe(el);
            ro.unobserve(el);
            ro.unobserve(el);
            ro.disconnect();
            ro.disconnect();
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    // ---- delivery (Resize Observer 1 §3.4) -----------------------------------

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#create-and-populate-resizeobserverentry-h", "3.4.4 Create and populate a ResizeObserverEntry")]
    public void Initial_observation_reports_every_box_size_after_the_rendering_update()
    {
        var host = new FakeLayoutHost();
        host.Sizes["t"] = new BoxSizes(BorderWidth: 230.4, BorderHeight: 80.6, ContentWidth: 200.4, ContentHeight: 50.6, PaddingLeft: 15, PaddingTop: 12);
        var (runtime, _) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            var t = document.createElement('div');
            t.id = 't';
            document.body.appendChild(t);
            globalThis.ro = new ResizeObserver(function (entries, obs) {
                var e = entries[0], r = e.contentRect;
                log.push([entries.length, e.target === t, obs === ro, this === ro,
                    e instanceof ResizeObserverEntry, e.contentBoxSize[0] instanceof ResizeObserverSize,
                    Object.isFrozen(e.contentBoxSize), r instanceof DOMRectReadOnly && !(r instanceof DOMRect),
                    r.x, r.y, r.width, r.height, r.top, r.left, r.right, r.bottom,
                    e.contentBoxSize[0].inlineSize, e.contentBoxSize[0].blockSize,
                    e.borderBoxSize[0].inlineSize, e.borderBoxSize[0].blockSize,
                    e.devicePixelContentBoxSize[0].inlineSize, e.devicePixelContentBoxSize[0].blockSize].join(','));
            });
            ro.observe(t);
            result = log.length;
        """).AsNumber.Should().Be(0);

        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false).Should().BeTrue();

        Eval(runtime, "result = log.join('|');").AsString.Should().Be(
            "1,true,true,true,true,true,true,true,15,12,200.4,50.6,12,15,215.4,62.6,200.4,50.6,230.4,80.6,200,51");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#resize-observation-interface", "3.1 ResizeObservation")]
    public void Element_without_a_box_reports_zero_size_once()
    {
        var (runtime, _) = BuildEnv(new FakeLayoutHost());
        Eval(runtime, """
            globalThis.log = [];
            var ro = new ResizeObserver(function (entries) {
                var e = entries[0];
                log.push(e.contentRect.width + 'x' + e.contentRect.height + '/' + e.borderBoxSize[0].inlineSize);
            });
            ro.observe(document.createElement('div'));
        """);

        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false).Should().BeTrue();
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: false).Should().BeFalse();

        Eval(runtime, "result = log.join('|');").AsString.Should().Be("0x0/0");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#dom-resizeobserveroptions-box", "2.1 ResizeObserverBoxOptions")]
    public void Later_changes_are_reported_only_for_the_observed_box()
    {
        var host = new FakeLayoutHost();
        host.Sizes["a"] = new BoxSizes(120, 40, 100, 20, 10, 10);
        host.Sizes["b"] = new BoxSizes(120, 40, 100, 20, 10, 10);
        var (runtime, _) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            var ro = new ResizeObserver(function (entries) {
                log.push(entries.map(e => e.target.id + ':' + e.borderBoxSize[0].inlineSize).join(','));
            });
            for (var id of ['a', 'b']) {
                var el = document.createElement('div');
                el.id = id;
                document.body.appendChild(el);
            }
            ro.observe(document.getElementById('a'), { box: 'border-box' });
            ro.observe(document.getElementById('b'), { box: 'content-box' });
        """);
        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false);

        // Padding grows on both: the border box changes, the content box does not.
        host.Sizes["a"] = new BoxSizes(140, 40, 100, 20, 20, 10);
        host.Sizes["b"] = new BoxSizes(140, 40, 100, 20, 20, 10);
        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false).Should().BeFalse("one rendering update per frame");
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: false).Should().BeTrue();

        Eval(runtime, "result = log.join('|');").AsString.Should().Be("a:120,b:120|a:140");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#gather-active-observations-h", "3.4.1 Gather active resize observations at depth")]
    public void Changes_wait_for_a_current_layout_until_the_page_settles()
    {
        var host = new FakeLayoutHost();
        host.Sizes["t"] = new BoxSizes(100, 20, 100, 20, 0, 0);
        var (runtime, doc) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            var t = document.createElement('div');
            t.id = 't';
            document.body.appendChild(t);
            new ResizeObserver(function (entries) { log.push(entries[0].contentRect.width); }).observe(t);
        """);
        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false);

        host.Sizes["t"] = new BoxSizes(300, 20, 300, 20, 0, 0);
        host.LayoutCurrent = false;
        doc.Body!.AppendChild(doc.CreateElement("p"));
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: false).Should().BeFalse("the frame has no layout to reuse");
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: true).Should().BeTrue();
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: true).Should().BeFalse("nothing changed since");

        Eval(runtime, "result = log.join('|');").AsString.Should().Be("100|300");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#broadcast-active-resize-observations", "3.4.5 Broadcast active resize observations")]
    public void Deeper_target_resized_by_a_callback_is_reported_in_the_same_update()
    {
        var host = new FakeLayoutHost();
        host.Sizes["p"] = new BoxSizes(100, 100, 100, 100, 0, 0);
        host.Sizes["c"] = new BoxSizes(50, 10, 50, 10, 0, 0);
        var (runtime, _) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            globalThis.errors = [];
            window.onerror = function (message) { errors.push(message); };
            var p = document.createElement('div');
            p.id = 'p';
            var c = document.createElement('div');
            c.id = 'c';
            p.appendChild(c);
            document.body.appendChild(p);
            new ResizeObserver(function (entries) {
                log.push(entries.map(e => e.target.id + ':' + e.contentRect.width).join(','));
                // The fake host reads data-w as the content width.
                if (entries.some(e => e.target === p)) c.dataset.w = String(p.getBoundingClientRect().width + c.offsetWidth);
            }).observe(p);
        """);
        Eval(runtime, "new ResizeObserver(function (entries) { log.push(entries.map(e => e.target.id + ':' + e.contentRect.width).join(',')); }).observe(document.getElementById('c'));");

        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false).Should().BeTrue();

        Eval(runtime, "result = log.join('|') + '/' + errors.length;").AsString.Should().Be("p:100|c:50|c:150/0");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#deliver-resize-error", "3.4.6 Deliver Resize Loop Error")]
    public void Callback_that_resizes_its_own_target_reports_a_loop_error_and_waits_for_the_next_frame()
    {
        var host = new FakeLayoutHost();
        host.Sizes["t"] = new BoxSizes(10, 10, 10, 10, 0, 0);
        var (runtime, _) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            globalThis.errors = [];
            window.onerror = function (message) { errors.push(message); };
            var t = document.createElement('div');
            t.id = 't';
            document.body.appendChild(t);
            new ResizeObserver(function (entries) {
                var w = entries[0].contentRect.width;
                log.push(w);
                t.dataset.w = String(w + 1);
            }).observe(t);
        """);

        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false).Should().BeTrue();
        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: true).Should().BeFalse("only the callback changed the size");
        ResizeObserverBinding.Update(runtime, frameTime: 50, settling: false).Should().BeTrue();

        Eval(runtime, "result = log.join(',') + '/' + errors.length + '/' + errors[0];").AsString.Should().Be(
            "10,11/2/ResizeObserver loop completed with undelivered notifications.");
    }

    [SpecFact]
    [Spec("resize-observer", "https://drafts.csswg.org/resize-observer/#dom-resizeobserver-unobserve", "2.1 unobserve()")]
    public void Unobserved_and_disconnected_targets_are_not_reported()
    {
        var host = new FakeLayoutHost();
        host.Sizes["a"] = new BoxSizes(10, 10, 10, 10, 0, 0);
        var (runtime, _) = BuildEnv(host);
        Eval(runtime, """
            globalThis.log = [];
            var a = document.createElement('div');
            a.id = 'a';
            document.body.appendChild(a);
            var one = new ResizeObserver(function () { log.push('one'); });
            one.observe(a);
            one.observe(a, { box: 'border-box' });
            var two = new ResizeObserver(function () { log.push('two'); });
            two.observe(a);
            two.unobserve(a);
            var three = new ResizeObserver(function () { log.push('three'); });
            three.observe(a);
            three.disconnect();
        """);

        ResizeObserverBinding.Update(runtime, frameTime: 0, settling: false);

        Eval(runtime, "result = log.join(',');").AsString.Should().Be("one");
    }

    private static (JsRuntime, Document) BuildEnv(ILayoutHost? layoutHost = null)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"),
            new WindowInstallOptions(InnerWidth: 800, InnerHeight: 600, LayoutHost: layoutHost));
        return (runtime, doc);
    }

    /// <summary>Box sizes by element id. A <c>data-w</c> attribute overrides the
    /// content and border width, so a script can resize a target.</summary>
    private sealed class FakeLayoutHost : ILayoutHost
    {
        public GeometryVersion GeometryVersion => default;

        public readonly Dictionary<string, BoxSizes> Sizes = new();
        public bool LayoutCurrent = true;

        public bool IsLayoutCurrent => LayoutCurrent;

        public bool TryGetBoxSizes(Element element, out BoxSizes sizes)
        {
            if (!Sizes.TryGetValue(element.Id, out sizes))
            {
                return false;
            }

            if (double.TryParse(element.GetAttribute("data-w"), System.Globalization.CultureInfo.InvariantCulture, out var w))
            {
                sizes = sizes with { ContentWidth = w, BorderWidth = w };
            }

            return true;
        }

        public bool TryGetBoundingClientRect(Element element, out ViewportRect rect)
        {
            var found = TryGetBoxSizes(element, out var s);
            rect = new ViewportRect(0, 0, s.BorderWidth, s.BorderHeight);
            return found;
        }

        public bool TryGetOffsetMetrics(Element element, out OffsetMetrics metrics)
        {
            var found = TryGetBoxSizes(element, out var s);
            metrics = new OffsetMetrics(s.BorderWidth, s.BorderHeight, 0, 0, s.BorderWidth, s.BorderHeight, null);
            return found;
        }

        public string GetComputedProperty(Element element, string propertyName) => string.Empty;

        public bool MatchMedia(string query) => false;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
