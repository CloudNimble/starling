using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Modules;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Loop;
using Starling.Spec;
namespace Starling.Bindings.Tests;

[TestClass]
public sealed class TimersTests
{
    [TestMethod]
    public void SetTimeout_returns_numeric_id_and_does_not_fire_before_delay()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, "globalThis.__fired = false; globalThis.__id = setTimeout(() => { __fired = true; }, 50);");

        runtime.GetGlobal("__id").Kind.Should().Be(JsValueKind.Number);
        runtime.GetGlobal("__id").AsNumber.Should().BeGreaterThan(0);

        loop.AdvanceBy(49);
        runtime.GetGlobal("__fired").AsBool.Should().BeFalse();

        loop.AdvanceBy(1); // cumulative 50
        runtime.GetGlobal("__fired").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void SetTimeout_zero_delay_fires_on_RunUntilIdle()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, "globalThis.__fired = false; setTimeout(() => { __fired = true; }, 0);");
        runtime.GetGlobal("__fired").AsBool.Should().BeFalse();

        loop.RunUntilIdle();
        runtime.GetGlobal("__fired").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void SetTimeout_forwards_extra_arguments()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__captured = null;
            setTimeout((a, b, c) => { globalThis.__captured = a + ':' + b + ':' + c; }, 10, 'a', 1, true);
        ");

        loop.AdvanceBy(10);
        runtime.GetGlobal("__captured").AsString.Should().Be("a:1:true");
    }

    [TestMethod]
    public void ClearTimeout_cancels_pending_handler()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__fired = false;
            var id = setTimeout(() => { __fired = true; }, 10);
            clearTimeout(id);
        ");

        loop.RunUntilIdle();
        runtime.GetGlobal("__fired").AsBool.Should().BeFalse();
    }

    [TestMethod]
    public void ClearTimeout_double_clear_is_noop()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            var id = setTimeout(() => {}, 10);
            clearTimeout(id);
            clearTimeout(id); // second clear must not throw
        ");

        loop.RunUntilIdle();
        // No exception is the assertion; sanity-check loop is empty.
        loop.PendingTimerCount.Should().Be(0);
    }

    [TestMethod]
    public void SetInterval_fires_repeatedly_and_clearInterval_stops_chain()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__count = 0;
            globalThis.__id = setInterval(() => { __count = __count + 1; }, 10);
        ");

        // WebEventLoop is deterministic: a single AdvanceBy(30) jumps clock
        // ahead before the first fire reschedules, so reschedules land at
        // now+delay (not original_due+delay) and only one fire happens. Step
        // the clock to model real-world wall-clock ticks.
        for (var i = 0; i < 3; i++)
        {
            loop.AdvanceBy(10);
        }

        runtime.GetGlobal("__count").AsNumber.Should().Be(3);

        Eval(runtime, "clearInterval(__id);");
        for (var i = 0; i < 3; i++)
        {
            loop.AdvanceBy(10);
        }

        runtime.GetGlobal("__count").AsNumber.Should().Be(3);
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Non_callable_handler_is_converted_to_a_string_and_does_not_throw_when_set()
    {
        var (runtime, loop, errors) = NewHost();

        Eval(runtime, "globalThis.__id = setTimeout('not a function', 0);");
        runtime.GetGlobal("__id").AsNumber.Should().BeGreaterThan(0);

        loop.RunUntilIdle();
        errors.Should().ContainSingle().Which.Should().Contain("SyntaxError");
    }

    [TestMethod]
    public void Negative_delay_clamps_to_zero()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, "globalThis.__fired = false; setTimeout(() => { __fired = true; }, -1000);");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__fired").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Timer_callback_drains_microtasks_for_promise_reactions()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__settled = false;
            setTimeout(() => {
                Promise.resolve(42).then(v => { globalThis.__settled = true; });
            }, 10);
        ");

        loop.AdvanceBy(10);
        runtime.GetGlobal("__settled").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Timer_resolved_promise_resumes_async_function()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__afterAwait = false;
            async function boot() {
                await new Promise(resolve => setTimeout(resolve, 0));
                globalThis.__afterAwait = true;
            }
            boot();
        ");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__afterAwait").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Wrapped_setTimeout_resolved_promise_resumes_async_function()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__trace = '';
            var originalSetTimeout = globalThis.setTimeout;
            globalThis.setTimeout = function (callback, delay) {
                return originalSetTimeout(function () {
                    globalThis.__trace += 'fire;';
                    return callback();
                }, delay);
            };
            globalThis.__afterAwait = false;
            async function boot() {
                globalThis.__trace += 'start;';
                await new Promise(resolve => globalThis.setTimeout(resolve, 0));
                globalThis.__trace += 'after;';
                globalThis.__afterAwait = true;
            }
            boot();
        ");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__afterAwait").AsBool.Should().BeTrue(runtime.GetGlobal("__trace").AsString);
    }

    [TestMethod]
    public void Dynamic_imported_async_function_resumes_after_timer()
    {
        var (runtime, loop, _) = NewHost();
        _ = new ModuleLoader(runtime, new MapModuleHost(new Dictionary<string, string>
        {
            ["runtime.js"] = """
                export const dotnet = {
                    async runMain() {
                        globalThis.__trace += 'run-start;';
                        await new Promise(resolve => globalThis.setTimeout(resolve, 0));
                        globalThis.__trace += 'run-after;';
                    }
                };
                """,
        }));

        Eval(runtime, @"
            globalThis.__trace = '';
            globalThis.__done = false;
            import('runtime.js').then(function (ns) {
                globalThis.__trace += 'imported;';
                ns.dotnet.runMain().then(function () {
                    globalThis.__trace += 'run-resolve;';
                    globalThis.__done = true;
                }, function (error) {
                    globalThis.__trace += 'run-reject:' + (error && error.message ? error.message : String(error)) + ';';
                });
            }, function (error) {
                globalThis.__trace += 'import-reject:' + (error && error.message ? error.message : String(error)) + ';';
            });
        ");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__done").AsBool.Should().BeTrue(runtime.GetGlobal("__trace").AsString);
        runtime.GetGlobal("__trace").AsString.Should().Be("imported;run-start;run-after;run-resolve;");
    }

    [TestMethod]
    public void Async_try_finally_return_await_resumes_after_timer()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__trace = '';
            globalThis.__done = false;
            async function runMain() {
                try {
                    globalThis.__trace += 'push;';
                    return await (async function () {
                        globalThis.__trace += 'before-timer;';
                        await new Promise(resolve => globalThis.setTimeout(resolve, 0));
                        globalThis.__trace += 'after-timer;';
                        return 42;
                    })();
                } finally {
                    globalThis.__trace += 'pop;';
                }
            }
            runMain().then(function (value) {
                globalThis.__trace += 'resolve:' + value + ';';
                globalThis.__done = true;
            }, function (error) {
                globalThis.__trace += 'reject:' + (error && error.message ? error.message : String(error)) + ';';
            });
        ");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__done").AsBool.Should().BeTrue(runtime.GetGlobal("__trace").AsString);
        runtime.GetGlobal("__trace").AsString.Should().Be("push;before-timer;after-timer;pop;resolve:42;");
    }

    [TestMethod]
    public void Async_try_finally_return_comma_await_resumes_after_timer()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__trace = '';
            globalThis.__done = false;
            function push() { globalThis.__trace += 'push;'; }
            function pop() { globalThis.__trace += 'pop;'; }
            async function nextStep() {
                globalThis.__trace += 'next;';
                return 42;
            }
            async function runMain() {
                try {
                    return push(),
                        await new Promise(resolve => globalThis.setTimeout(resolve, 0)),
                        await nextStep();
                } finally {
                    pop();
                }
            }
            runMain().then(function (value) {
                globalThis.__trace += 'resolve:' + value + ';';
                globalThis.__done = true;
            }, function (error) {
                globalThis.__trace += 'reject:' + (error && error.message ? error.message : String(error)) + ';';
            });
        ");

        loop.AdvanceBy(0);
        runtime.GetGlobal("__done").AsBool.Should().BeTrue(runtime.GetGlobal("__trace").AsString);
        runtime.GetGlobal("__trace").AsString.Should().Be("push;next;pop;resolve:42;");
    }

    [TestMethod]
    public void Handler_throw_is_routed_to_ConsoleSink_and_subsequent_timers_still_fire()
    {
        var (runtime, loop, errors) = NewHost();

        Eval(runtime, @"
            globalThis.__second = false;
            setTimeout(() => { throw new Error('boom'); }, 5);
            setTimeout(() => { globalThis.__second = true; }, 10);
        ");

        loop.AdvanceBy(10);
        errors.Should().NotBeEmpty();
        errors[0].Should().Contain("boom");
        runtime.GetGlobal("__second").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void SetInterval_handler_can_call_clearInterval_on_itself()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__count = 0;
            globalThis.__id = setInterval(() => {
                __count = __count + 1;
                if (__count >= 2) clearInterval(__id);
            }, 10);
        ");

        for (var i = 0; i < 5; i++)
        {
            loop.AdvanceBy(10);
        }

        runtime.GetGlobal("__count").AsNumber.Should().Be(2);
    }

    private const string TimersUrl = "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#timer-initialisation-steps";

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Zero_delay_chain_is_clamped_to_4ms_past_nesting_level_5()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__n = 0;
            setTimeout(function f() { __n++; if (__n < 1000) setTimeout(f, 0); }, 0);
        ");

        loop.RunUntilIdle();
        runtime.GetGlobal("__n").AsNumber.Should().Be(6);

        loop.AdvanceBy(3);
        runtime.GetGlobal("__n").AsNumber.Should().Be(6);
        loop.AdvanceBy(1);
        runtime.GetGlobal("__n").AsNumber.Should().Be(7);
        loop.AdvanceBy(40);
        runtime.GetGlobal("__n").AsNumber.Should().Be(17);
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Zero_delay_interval_repeats_are_clamped_to_4ms_past_nesting_level_5()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__n = 0;
            globalThis.__id = setInterval(function () { __n++; if (__n >= 1000) clearInterval(__id); }, 0);
        ");

        loop.RunUntilIdle();
        runtime.GetGlobal("__n").AsNumber.Should().Be(6);
        loop.AdvanceBy(8);
        runtime.GetGlobal("__n").AsNumber.Should().Be(8);
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Timeout_converts_as_a_Web_IDL_long()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__fired = [];
            setTimeout(() => __fired.push('wrapped'), 2 ** 32 + 20);
            setTimeout(() => __fired.push('string'), '10');
            setTimeout(() => __fired.push('nan'), NaN);
            setTimeout(() => __fired.push('huge'), 2 ** 31);
        ");

        loop.AdvanceBy(0);
        string.Join(",", ArrayStrings(runtime, "__fired")).Should().Be("nan,huge");
        loop.AdvanceBy(20);
        string.Join(",", ArrayStrings(runtime, "__fired")).Should().Be("nan,huge,string,wrapped");
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Timers_fire_in_expiry_order_and_equal_expiry_in_creation_order()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__order = [];
            setTimeout(() => __order.push('b'), 10);
            setTimeout(() => __order.push('a'), 5);
            setTimeout(() => __order.push('c'), 10);
            setTimeout(() => __order.push('d'), 0);
        ");

        loop.AdvanceBy(50);
        string.Join(",", ArrayStrings(runtime, "__order")).Should().Be("d,a,b,c");
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void Function_handler_runs_with_the_global_as_this()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__this = null;
            setTimeout(function () { 'use strict'; globalThis.__this = this === globalThis; }, 0);
        ");

        loop.RunUntilIdle();
        runtime.GetGlobal("__this").AsBool.Should().BeTrue();
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void String_handler_is_compiled_and_run_as_a_classic_script_when_the_timer_fires()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__seen = null;
            setTimeout('globalThis.__seen = typeof later + "":"" + (this === globalThis)', 0);
            setTimeout({ toString() { return 'globalThis.__object = 1'; } }, 0);
            globalThis.later = 1;
        ");

        loop.RunUntilIdle();
        runtime.GetGlobal("__seen").AsString.Should().Be("number:true");
        runtime.GetGlobal("__object").AsNumber.Should().Be(1);
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void String_handler_with_a_syntax_error_is_reported_and_other_timers_still_fire()
    {
        var (runtime, loop, errors) = NewHost();

        Eval(runtime, @"
            globalThis.__after = false;
            setTimeout('(', 0);
            setTimeout(() => { globalThis.__after = true; }, 0);
        ");

        loop.RunUntilIdle();
        errors.Should().ContainSingle().Which.Should().Contain("SyntaxError");
        runtime.GetGlobal("__after").AsBool.Should().BeTrue();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#dom-cleartimeout", "8.6")]
    public void ClearTimeout_and_clearInterval_share_one_id_space_and_ignore_unknown_ids()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__fired = [];
            var interval = setInterval(() => __fired.push('interval'), 10);
            var timeout = setTimeout(() => __fired.push('timeout'), 10);
            var wrapped = setTimeout(() => __fired.push('wrapped'), 10);
            clearTimeout(interval);
            clearInterval(timeout);
            clearTimeout(wrapped + 2 ** 32);
            clearTimeout(123456); clearTimeout('x'); clearTimeout(); clearInterval(-1);
            globalThis.__ids = [interval, timeout, wrapped].every(id => Number.isInteger(id) && id > 0);
        ");

        loop.AdvanceBy(50);
        runtime.GetGlobal("__fired").AsObject.Get("length").AsNumber.Should().Be(0);
        runtime.GetGlobal("__ids").AsBool.Should().BeTrue();
    }

    [SpecFact]
    [Spec("html", TimersUrl, "8.6")]
    public void An_id_the_page_was_never_given_does_not_cancel_an_interval()
    {
        var (runtime, loop, _) = NewHost();

        Eval(runtime, @"
            globalThis.__count = 0;
            globalThis.__id = setInterval(() => { __count++; }, 10);
        ");
        loop.AdvanceBy(10);
        Eval(runtime, "for (var i = 1; i < 10; i++) { if (i !== __id) clearTimeout(i); }");
        loop.AdvanceBy(10);
        loop.AdvanceBy(10);

        runtime.GetGlobal("__count").AsNumber.Should().Be(3);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#microtask-queuing", "8.7")]
    public void QueueMicrotask_reports_a_throwing_callback_and_runs_the_next_one()
    {
        var (runtime, _, errors) = NewHost();

        Eval(runtime, @"
            globalThis.__next = false;
            queueMicrotask(() => { throw new Error('micro boom'); });
            queueMicrotask(() => { globalThis.__next = true; });
        ");

        errors.Should().ContainSingle().Which.Should().Contain("micro boom");
        runtime.GetGlobal("__next").AsBool.Should().BeTrue();
    }

    // ----- helpers ---------------------------------------------------------

    private static (JsRuntime Runtime, WebEventLoop Loop, List<string> Errors) NewHost()
    {
        var runtime = new JsRuntime();
        var loop = new WebEventLoop();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, msg) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(msg);
            }
        };
        TimersBinding.Install(runtime, loop, "Window");
        return (runtime, loop, errors);
    }

    private static string[] ArrayStrings(JsRuntime runtime, string name)
    {
        var array = runtime.GetGlobal(name).AsObject;
        var length = (int)array.Get("length").AsNumber;
        var items = new string[length];
        for (var i = 0; i < length; i++)
        {
            items[i] = JsValue.ToStringValue(array.Get(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return items;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        return new JsVm(runtime).Run(chunk);
    }

    private sealed class MapModuleHost(Dictionary<string, string> modules) : IModuleHost
    {
        public string? Resolve(string specifier, string? referrer) =>
            modules.ContainsKey(specifier) ? specifier : null;

        public Task<string?> FetchSourceAsync(string resolvedUrl, ModuleType type, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(modules.TryGetValue(resolvedUrl, out var source) ? source : null);
    }
}
