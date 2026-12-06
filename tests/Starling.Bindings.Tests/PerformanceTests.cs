using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Loop;
using Starling.Spec;
namespace Starling.Bindings.Tests;

[TestClass]
public sealed class PerformanceTests
{
    [TestMethod]
    public void Performance_now_returns_number()
    {
        var runtime = BuildEnv();
        Eval(runtime, "result = typeof performance.now();")
            .AsString.Should().Be("number");
    }

    [TestMethod]
    public void Performance_now_is_monotonic_nondecreasing()
    {
        var runtime = BuildEnv();
        Eval(runtime, """
            var a = performance.now();
            var b = performance.now();
            var c = performance.now();
            result = (b >= a) && (c >= b);
        """).AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void TimeOrigin_is_pinned_at_install()
    {
        var origin = 1_700_000_000_000d;
        var runtime = BuildEnvWithClock(() => origin);
        Eval(runtime, "result = performance.timeOrigin;")
            .AsNumber.Should().Be(origin);
    }

    [TestMethod]
    public void Now_is_zero_or_more_relative_to_install()
    {
        var runtime = BuildEnv();
        Eval(runtime, "result = performance.now() >= 0;")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Legacy_timing_and_navigation_are_present()
    {
        var origin = 1_700_000_000_000d;
        var runtime = BuildEnvWithClock(() => origin);
        Eval(runtime, """
            result = (typeof performance.timing.navigationStart === 'number') &&
                     (performance.timing.navigationStart === 1700000000000) &&
                     (performance.timing.domComplete === performance.timing.loadEventEnd) &&
                     (performance.navigation.type === 0) &&
                     (performance.navigation.redirectCount === 0);
        """).AsBool.Should().BeTrue();
    }

    [SpecFact]
    [Spec("user-timing", "https://w3c.github.io/user-timing/#mark-method", "3.1.1 mark() method")]
    public void Mark_returns_a_stored_entry_with_the_current_time_and_a_cloned_detail()
    {
        var (runtime, loop) = BuildTimelineEnv();
        loop.AdvanceBy(25);
        Eval(runtime, """
            var d = { n: 1 };
            var m = performance.mark('a', { detail: d });
            result = [m instanceof PerformanceMark, m instanceof PerformanceEntry, m.name, m.entryType,
                      m.startTime, m.duration, m.detail.n, m.detail !== d, m.detail === m.detail,
                      JSON.stringify(m.toJSON()).replace(/"navigationId":(\d+)/, (_, id) => '"navigationId":' + (id == m.navigationId)), performance.getEntriesByType('mark')[0] === m,
                      performance.mark('b').detail, performance.mark('c', { startTime: 5 }).startTime].join('|');
        """).AsString.Should().Be(
            "true|true|a|mark|25|0|1|true|true|{\"name\":\"a\",\"entryType\":\"mark\",\"startTime\":25,\"duration\":0,\"navigationId\":true}|true||5");
    }

    [SpecFact]
    [Spec("user-timing", "https://w3c.github.io/user-timing/#the-performancemark-constructor", "4.1 PerformanceMark constructor")]
    public void Mark_rejects_negative_times_and_timing_attribute_names()
    {
        var (runtime, _) = BuildTimelineEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e instanceof DOMException ? e.name : e.constructor.name; } }
            var made = new PerformanceMark('x', { startTime: 7 });
            result = [err(() => performance.mark('n', { startTime: -1 })),
                      err(() => new PerformanceMark('n', { startTime: -1 })),
                      err(() => performance.mark('navigationStart')),
                      made.startTime, performance.getEntriesByName('x').length,
                      performance.getEntriesByName('n').length].join('|');
        """).AsString.Should().Be("TypeError|TypeError|SyntaxError|7|0|0");
    }

    [SpecFact]
    [Spec("user-timing", "https://w3c.github.io/user-timing/#measure-method", "3.1.3 measure() method")]
    public void Measure_resolves_start_and_end_from_marks_times_and_options()
    {
        var (runtime, loop) = BuildTimelineEnv();
        loop.AdvanceBy(10);
        Eval(runtime, "performance.mark('a');");
        loop.AdvanceBy(20);
        Eval(runtime, "performance.mark('b');");
        loop.AdvanceBy(10);
        Eval(runtime, """
            function s(m) { return m.entryType + ':' + m.startTime + '+' + m.duration; }
            var withDetail = performance.measure('m6', { start: 2, end: 'a', detail: [1] });
            result = [s(performance.measure('m1')),
                      s(performance.measure('m2', 'a')),
                      s(performance.measure('m3', 'a', 'b')),
                      s(performance.measure('m4', { start: 'a', duration: 5 })),
                      s(performance.measure('m5', { end: 'b', duration: 5 })),
                      s(withDetail) + ':' + withDetail.detail[0],
                      s(performance.measure('m7', undefined, 'a')),
                      s(performance.measure('m8', 'navigationStart')),
                      s(performance.measure('m9', 'b', 'a')),
                      performance.measure('m0').detail,
                      performance.measure('m1b') instanceof PerformanceMeasure,
                      performance.getEntriesByType('measure').length].join('|');
        """).AsString.Should().Be(
            "measure:0+40|measure:10+30|measure:10+20|measure:10+5|measure:25+5|measure:2+8:1|measure:0+10|measure:0+40|measure:30+-20||true|11");
    }

    [SpecFact]
    [Spec("user-timing", "https://w3c.github.io/user-timing/#measure-method", "3.1.3 measure() method")]
    public void Measure_throws_for_unknown_marks_and_invalid_options()
    {
        var (runtime, _) = BuildTimelineEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e instanceof DOMException ? e.name : e.constructor.name; } }
            performance.mark('a');
            result = [err(() => performance.measure('m', 'missing')),
                      err(() => performance.measure('m', 'a', 'missing')),
                      err(() => performance.measure('m', { start: 'a' }, 'a')),
                      err(() => performance.measure('m', { detail: 1 })),
                      err(() => performance.measure('m', { start: 1, duration: 1, end: 2 })),
                      err(() => performance.measure('m', { start: -1 })),
                      performance.getEntriesByType('measure').length].join('|');
        """).AsString.Should().Be("SyntaxError|SyntaxError|TypeError|TypeError|TypeError|TypeError|0");
    }

    [SpecFact]
    [Spec("performance-timeline", "https://w3c.github.io/performance-timeline/#filter-buffer-map-by-name-and-type", "5.4 Filter buffer map by name and type")]
    public void Timeline_queries_sort_by_start_time_and_clear_by_name()
    {
        var (runtime, _) = BuildTimelineEnv();
        Eval(runtime, """
            function names(list) { return list.map(e => e.name).join(','); }
            performance.mark('x', { startTime: 30 });
            performance.mark('y', { startTime: 10 });
            performance.measure('z', { start: 20, end: 25 });
            var r = [names(performance.getEntries()),
                     performance.getEntriesByName('x', 'mark').length,
                     performance.getEntriesByName('x', 'measure').length,
                     performance.getEntriesByType('resource').length];
            performance.clearMarks('x');
            r.push(names(performance.getEntries()));
            performance.clearMarks();
            performance.clearMeasures('other');
            r.push(names(performance.getEntries()));
            performance.clearMeasures();
            r.push(performance.getEntries().length);
            result = r.join('|');
        """).AsString.Should().Be("y,z,x|1|0|0|y,z|z|0");
    }

    [SpecFact]
    [Spec("performance-timeline", "https://w3c.github.io/performance-timeline/#queue-the-performanceobserver-task", "5.3 Queue the PerformanceObserver task")]
    public void Observer_receives_entries_in_a_later_task()
    {
        var (runtime, loop) = BuildTimelineEnv();
        Eval(runtime, """
            globalThis.calls = [];
            globalThis.po = new PerformanceObserver(function (list, obs, options) {
                calls.push(list.getEntries().map(e => e.name).join(',') + '/' + (obs === po) + '/'
                    + options.droppedEntriesCount + '/' + list.getEntriesByType('measure').length + '/'
                    + list.getEntriesByName('a', 'mark').length);
            });
            po.observe({ entryTypes: ['mark', 'measure', 'resource'] });
            performance.mark('a');
            performance.measure('m', 'a');
            result = calls.length;
        """).AsNumber.Should().Be(0);

        loop.AdvanceBy(0);
        Eval(runtime, "performance.mark('b'); result = 0;");
        loop.AdvanceBy(0);

        Eval(runtime, "result = calls.join('|');").AsString.Should().Be("a,m/true/0/1/1|b/true/undefined/0/0");
    }

    [SpecFact]
    [Spec("performance-timeline", "https://w3c.github.io/performance-timeline/#observe-method", "4.2 observe() method")]
    public void Buffered_observe_replays_earlier_entries_and_takeRecords_empties_the_buffer()
    {
        var (runtime, loop) = BuildTimelineEnv();
        Eval(runtime, """
            globalThis.calls = 0;
            performance.mark('early');
            globalThis.po = new PerformanceObserver(function () { calls++; });
            po.observe({ type: 'mark', buffered: true });
            result = po.takeRecords().map(e => e.name).join(',') + '/' + po.takeRecords().length;
        """).AsString.Should().Be("early/0");

        loop.AdvanceBy(0);
        Eval(runtime, "po.disconnect(); performance.mark('later'); result = 0;");
        loop.AdvanceBy(0);

        Eval(runtime, "result = calls;").AsNumber.Should().Be(0);
    }

    [SpecFact]
    [Spec("performance-timeline", "https://w3c.github.io/performance-timeline/#observe-method", "4.2 observe() method")]
    public void Observe_validates_options_and_ignores_unsupported_types()
    {
        var (runtime, loop) = BuildTimelineEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e instanceof DOMException ? e.name : e.constructor.name; } }
            globalThis.calls = 0;
            var po = new PerformanceObserver(function () {});
            var ignored = new PerformanceObserver(function () { calls++; });
            ignored.observe({ type: 'resource' });
            var r = [err(() => po.observe()),
                     err(() => po.observe({ entryTypes: ['mark'], type: 'mark' })),
                     err(() => po.observe({ entryTypes: ['mark'], buffered: true }))];
            po.observe({ type: 'mark' });
            r.push(err(() => po.observe({ entryTypes: ['mark'] })));
            performance.mark('a');
            result = r.join('|');
        """).AsString.Should().Be("TypeError|TypeError|TypeError|InvalidModificationError");

        loop.AdvanceBy(0);
        Eval(runtime, "result = calls;").AsNumber.Should().Be(0);
    }

    [SpecFact]
    [Spec("performance-timeline", "https://w3c.github.io/performance-timeline/#supportedentrytypes-attribute", "4.5 supportedEntryTypes attribute")]
    public void Supported_entry_types_lists_only_produced_entry_types()
    {
        var (runtime, _) = BuildTimelineEnv();
        Eval(runtime, """
            var types = PerformanceObserver.supportedEntryTypes;
            result = types.join(',') + '|' + Object.isFrozen(types) + '|' + (types === PerformanceObserver.supportedEntryTypes);
        """).AsString.Should().Be("mark,measure,navigation|true|true");
    }

    [SpecFact]
    [Spec("resource-timing", "https://w3c.github.io/resource-timing/#sec-extensions-performance-interface", "3.5 Extensions to the Performance interface")]
    public void Resource_timing_buffer_methods_run_with_no_resource_entries()
    {
        var (runtime, _) = BuildTimelineEnv();
        Eval(runtime, """
            var err = f => { try { f(); return 'ok'; } catch (e) { return e.name; } };
            result = [performance.clearResourceTimings(), performance.setResourceTimingBufferSize(250),
                      err(() => performance.setResourceTimingBufferSize()), performance.onresourcetimingbufferfull === null,
                      performance.getEntriesByType('resource').length].join('|');
        """).AsString.Should().Be("||TypeError|true|0");
    }

    // A window whose performance.now() reads the event-loop clock, with timers
    // installed so queued tasks run when the test advances the loop.
    private static (JsRuntime Runtime, WebEventLoop Loop) BuildTimelineEnv()
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        var loop = new WebEventLoop();
        var state = Js.Hosting.WindowState.Create("https://example.com/");
        PerformanceBinding.Install(runtime, () => 1_700_000_000_000d, () => loop.NowMilliseconds, state.Navigation, "https://example.com/");
        WindowBinding.Install(runtime, doc, state);
        TimersBinding.Install(runtime, loop, "Window");
        return (runtime, loop);
    }

    private static JsRuntime BuildEnv()
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("https://example.com/"));
        return runtime;
    }

    private static JsRuntime BuildEnvWithClock(Func<double> wallClock)
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        // Install Window first (it calls PerformanceBinding.Install with the
        // default wall clock); then re-install with the test seam. Re-install
        // is no-op when 'performance' already exists, so we install Performance
        // before Window to win the race for the property.
        var state = Js.Hosting.WindowState.Create("https://example.com/");
        PerformanceBinding.Install(runtime, wallClock, null, state.Navigation, "https://example.com/");
        WindowBinding.Install(runtime, doc, state);
        return runtime;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
