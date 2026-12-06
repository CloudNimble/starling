// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Modules;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Js.Tests.Runtime;

/// <summary>
/// What script can observe about a function before, at and after its first
/// call: errors in a function that never runs, the function's own properties,
/// and the bindings its body reaches when the first call happens long after
/// the enclosing code has finished.
/// </summary>
[TestClass]
public class FunctionFirstCallTests
{
    private static string Eval(string source)
    {
        var runtime = new JsRuntime();
        var value = new JsVm(runtime).Run(JsCompiler.CompileForEval(new JsParser(source).ParseProgram()));
        return JsValue.ToStringValue(value);
    }

    // ---- Errors in a function that never runs -------------------------------

    // BODY is a script whose only error sits inside a function that is never
    // called. The script must be rejected before its first statement runs.
    [TestMethod]
    [DataRow("function f() { break; }")]
    [DataRow("function f() { continue; }")]
    [DataRow("function f() { x: { continue x; } }")]
    [DataRow("function f() { while (1) { break missing; } }")]
    [DataRow("function f() { switch (1) { case 1: continue; } }")]
    [DataRow("function f() { g: switch (1) { case 1: for (;;) { continue g; } } }")]
    [DataRow("function f() { 1 = 2; }")]
    [DataRow("function f() { 1++; }")]
    [DataRow("function f() { --1; }")]
    [DataRow("function f() { [a] += 1; }")]
    [DataRow("function f() { ({ a } *= 1); }")]
    [DataRow("function f() { 1 ??= 2; }")]
    [DataRow("function f() { [1] = []; }")]
    [DataRow("function f() { ({ a: 1 } = {}); }")]
    [DataRow("function f() { for ([1] of []) {} }")]
    [DataRow("function f(o) { return o.#x; }")]
    [DataRow("function f(o) { return #x in o; }")]
    [DataRow("class C { m(o) { return o.#missing; } }")]
    [DataRow("class C { #x; m() { delete this.#x; } }")]
    [DataRow("class C { #x; m() { return () => { delete this.#x; }; } }")]
    [DataRow("function f() { class D { x = arguments; } }")]
    [DataRow("function f() { class D { x = () => arguments; } }")]
    [DataRow("class C { m() { class D { static x = arguments; } } }")]
    [DataRow("var f = function () { break; };")]
    [DataRow("var f = () => { continue; };")]
    [DataRow("var f = () => 1 = 2;")]
    [DataRow("var o = { m() { break; } };")]
    [DataRow("var o = { get p() { return 1++; } };")]
    [DataRow("var o = { set p(v) { v.#x = 1; } };")]
    [DataRow("class C { m() { break; } }")]
    [DataRow("class C { static m() { 1 = 2; } }")]
    [DataRow("class C { get p() { continue; } }")]
    [DataRow("class C { *g() { yield 1++; } }")]
    [DataRow("class C { async m() { await (1 = 2); } }")]
    [DataRow("function outer() { function inner() { break; } }")]
    [DataRow("function outer() { return () => function () { return { m() { 1++; } }; }; }")]
    [DataRow("function outer(a = function () { break; }) {}")]
    [DataRow("function* g() { function h() { continue; } }")]
    [DataRow("async function a() { var h = async () => { break; }; }")]
    [DataRow("function f() { let x; let x; }")]
    [DataRow("function f() { 'use strict'; with (f) {} }")]
    [DataRow("function f() { return; } function g() { yield: 1; break yield2; }")]
    [DataRow("function f() { new.target = 1; }")]
    [DataRow("function f() { super.x; }")]
    [DataRow("function f() { await: 1; } async function g() { function h() { 1 = 1; } }")]
    public void Error_in_a_function_that_never_runs_rejects_the_whole_script(string body)
    {
        var source = "globalThis.ran = false; globalThis.kind = 'none';\n"
            + "try { (0, eval)(" + Quote("globalThis.ran = true;\n" + body) + "); }\n"
            + "catch (e) { globalThis.kind = e instanceof SyntaxError ? 'SyntaxError' : String(e); }\n"
            + "globalThis.kind + ':' + globalThis.ran;";

        Eval(source).Should().Be("SyntaxError:false");
    }

    [TestMethod]
    [DataRow("function f() { break; }")]
    [DataRow("var f = () => { 1 = 2; };")]
    [DataRow("class C { m(o) { return o.#missing; } }")]
    [DataRow("function outer() { function inner() { x: { continue x; } } }")]
    public void Error_in_a_function_that_never_runs_rejects_new_Function(string body)
    {
        var source = "var kind = 'none';\n"
            + "try { new Function(" + Quote(body) + "); }\n"
            + "catch (e) { kind = e instanceof SyntaxError ? 'SyntaxError' : String(e); }\n"
            + "kind;";

        Eval(source).Should().Be("SyntaxError");
    }

    [TestMethod]
    public void Error_in_a_function_that_never_runs_rejects_compilation()
    {
        var compile = () => JsCompiler.Compile(
            new JsParser("var ran = true;\nfunction f() {\n  break;\n}").ParseProgram());

        compile.Should().Throw<JsParseException>().Which.Position.Line.Should().Be(3);
    }

    // ---- Properties of a function that has not run --------------------------

    [TestMethod]
    public void Function_that_has_not_run_reports_its_source_length_and_name()
        => Eval("""
            function decl(a, b = 1, ...c) { return a; }
            var expr = function named(x, y, z) { return named; };
            var arrow = (p, q) => p + q;
            var o = { method(a) {}, get g() { return 1; }, set g(v) {}, ['comp' + 1]() {} };
            class C { m(a, b) {} static s() {} #p() {} get acc() { return 1; } }
            function* gen(a) { yield a; }
            async function asy(a, b) { await a; }
            var g = Object.getOwnPropertyDescriptor(o, 'g');
            [
                decl.toString(), decl.length, decl.name,
                expr.toString(), expr.length, expr.name,
                arrow.toString(), arrow.length, arrow.name,
                o.method.toString(), o.method.length, o.method.name,
                g.get.toString(), g.get.name, g.set.toString(), g.set.length, g.set.name,
                o.comp1.name,
                C.prototype.m.toString(), C.prototype.m.length, C.prototype.m.name,
                C.s.name, Object.getOwnPropertyDescriptor(C.prototype, 'acc').get.name,
                gen.toString(), gen.length, gen.name,
                asy.toString(), asy.length, asy.name,
                typeof decl.prototype, typeof arrow.prototype, typeof o.method.prototype,
                Object.getPrototypeOf(gen) === Object.getPrototypeOf(function* () {}),
                Object.getPrototypeOf(asy) === Object.getPrototypeOf(async function () {}),
            ].join('|');
            """)
            .Should().Be(string.Join('|',
                "function decl(a, b = 1, ...c) { return a; }", "1", "decl",
                "function named(x, y, z) { return named; }", "3", "named",
                "(p, q) => p + q", "2", "arrow",
                "method(a) {}", "1", "method",
                "get g() { return 1; }", "get g", "set g(v) {}", "1", "set g",
                "comp1",
                "m(a, b) {}", "2", "m",
                "s", "get acc",
                "function* gen(a) { yield a; }", "1", "gen",
                "async function asy(a, b) { await a; }", "2", "asy",
                "object", "undefined", "undefined",
                "true", "true"));

    [TestMethod]
    public void Function_that_has_not_run_can_be_bound_and_constructed()
        => Eval("""
            function Point(x, y) { this.x = x; this.y = y; }
            var bound = Point.bind(null, 1);
            var p = new bound(2);
            var q = Reflect.construct(Point, [3, 4]);
            [bound.name, bound.length, p instanceof Point, p.x, p.y, q.x, q.y].join();
            """)
            .Should().Be("bound Point,1,true,1,2,3,4");

    // ---- First call after the enclosing code has finished -------------------

    [TestMethod]
    public void Closures_made_in_a_loop_keep_their_own_binding_when_first_called_later()
        => Eval("""
            var lets = [], vars = [], ofs = [];
            for (let i = 0; i < 3; i++) { lets.push(() => i); }
            for (var j = 0; j < 3; j++) { vars.push(function () { return j; }); }
            for (const k of ['a', 'b']) { ofs.push(function () { return k; }); }
            [lets.map(f => f()), vars.map(f => f()), ofs.map(f => f())].join('|');
            """)
            .Should().Be("0,1,2|3,3,3|a,b");

    // Each row reads an enclosing binding from a place other than a plain
    // expression statement, and reassigns the binding before the first call.
    [TestMethod]
    [DataRow("function f() { let { a = outer } = {}; return a; }")]
    [DataRow("function f() { var [a = outer] = []; return a; }")]
    [DataRow("function f() { let { [outer]: a } = { late: 'late', early: 'early' }; return a; }")]
    [DataRow("function f() { for (let { a = outer } of [{}]) { return a; } }")]
    [DataRow("function f() { for (let [a = outer] = []; ;) { return a; } }")]
    [DataRow("function f() { try { throw {}; } catch ({ a = outer }) { return a; } }")]
    [DataRow("function f() { let { a = () => outer } = {}; return a(); }")]
    [DataRow("function f() { switch (1) { case 1: let outer = 'inner'; } return outer; }")]
    [DataRow("function f() { switch (1) { case 1: class outer {} } return outer; }")]
    [DataRow("function f() { return (function () { switch (1) { case 1: let outer = 'inner'; } return outer; })(); }")]
    [DataRow("function f() { var seen; try { import((seen = outer, 'x')); } catch (e) { } return seen; }")]
    public void Function_first_called_later_reads_the_enclosing_binding(string declaration)
        => Eval($$"""
            var read = (function () {
                var outer = 'early';
                {{declaration}}
                var result = function () { return f(); };
                outer = 'late';
                return result;
            })();
            read();
            """)
            .Should().Be("late");

    [TestMethod]
    public void First_call_with_little_stack_left_runs_or_throws_a_RangeError()
        => Eval("""
            function fresh(a) { var o = { v: [a, [a, [a]]] }; return o.v[1][1][0] === a ? 'ran' : 'wrong'; }
            function dive() {
                try {
                    return [0].map(dive)[0];
                } catch (e) {
                    try {
                        return fresh(1);
                    } catch (inner) {
                        return inner instanceof RangeError ? 'RangeError' : 'other: ' + inner;
                    }
                }
            }
            dive();
            """)
            .Should().BeOneOf("ran", "RangeError");

    [TestMethod]
    public void Function_first_called_after_its_enclosing_functions_returned_reaches_their_bindings()
        => Eval("""
            function outer(a) {
                var unusedByMiddle = a * 2;
                let counter = 0;
                function middle() {
                    return {
                        read: function () { return unusedByMiddle + ':' + counter; },
                        bump: () => { counter++; unusedByMiddle++; },
                    };
                }
                return middle();
            }
            var first = outer(1), second = outer(10);
            first.bump(); first.bump(); second.bump();
            [first.read(), second.read()].join('|');
            """)
            .Should().Be("4:2|21:1");

    [TestMethod]
    public void Sibling_function_declared_later_is_reached_on_a_late_first_call()
        => Eval("""
            var api = (function () {
                function a() { return b() + 1; }
                function b() { return c; }
                var c = 40;
                return { a: a, setC: function (v) { c = v; } };
            })();
            var before = api.a();
            api.setC(1);
            [before, api.a()].join();
            """)
            .Should().Be("41,2");

    [TestMethod]
    public void Lexical_binding_read_by_a_closure_throws_until_it_is_initialized()
        => Eval("""
            var log = [];
            function make() {
                var read = () => value;
                try { read(); } catch (e) { log.push(e instanceof ReferenceError); }
                let value = 7;
                return read;
            }
            var read = make();
            log.push(read());
            var early = function () { return late; };
            try { early(); } catch (e) { log.push(e instanceof ReferenceError); }
            const late = 9;
            log.push(early());
            var writeConst = () => { late = 1; };
            try { writeConst(); } catch (e) { log.push(e instanceof TypeError); }
            log.join();
            """)
            .Should().Be("true,7,true,9,true");

    [TestMethod]
    public void Arrow_first_called_later_sees_the_this_arguments_and_new_target_of_its_function()
        => Eval("""
            function Maker(a, b) {
                this.tag = 'made';
                this.get = () => [this.tag, arguments.length, arguments[1], new.target === Maker].join(':');
                this.nested = () => () => this.tag + arguments[0];
            }
            var m = new Maker('x', 'y');
            var o = { tag: 'o', f() { return () => this.tag; } };
            var late = o.f();
            class Base { who() { return 'base'; } }
            class Derived extends Base {
                constructor() { super(); this.viaSuper = () => super.who(); }
                who() { return 'derived'; }
            }
            [m.get(), m.nested()(), late(), late.call({ tag: 'other' }), new Derived().viaSuper()].join('|');
            """)
            .Should().Be("made:2:y:true|madex|o|o|base");

    [TestMethod]
    public void Named_function_expression_first_called_later_sees_its_own_name()
        => Eval("""
            var f = function fact(n) { return n <= 1 ? 1 : n * fact(n - 1); };
            var g = function self() { self = 1; return typeof self; };
            var h = function strictSelf() { 'use strict'; try { strictSelf = 1; } catch (e) { return e instanceof TypeError; } };
            var inner = function outerName() { return function () { return outerName === inner; }; };
            [f(5), g(), h(), inner()()].join();
            """)
            .Should().Be("120,function,true,true");

    [TestMethod]
    public void Default_parameters_run_in_their_own_scope_on_the_first_call()
        => Eval("""
            var x = 'outer';
            function f(a = x, b = () => a, c = b()) { var x = 'inner'; a = 'changed'; return [a, b(), c, x].join(':'); }
            function g(p = () => q, q = 2) { return p(); }
            function h(a, b = () => arguments.length) { return b(); }
            [f(), f('arg'), g(), h(1, undefined, 3)].join('|');
            """)
            .Should().Be("changed:changed:outer:inner|changed:changed:arg:inner|2|3");

    [TestMethod]
    public void Function_whose_first_call_is_reentrant_runs_each_activation()
        => Eval("""
            function viaDefault(n, rest = n > 0 ? viaDefault(n - 1) : 'end') { return n + '>' + rest; }
            var o = { depth: 0, get chain() { return this.depth++ < 3 ? 'g' + this.chain : '.'; } };
            function mutualA(n) { return n === 0 ? 'a' : mutualB(n - 1); }
            function mutualB(n) { return n === 0 ? 'b' : mutualA(n - 1); }
            [viaDefault(2), o.chain, mutualA(3)].join('|');
            """)
            .Should().Be("2>1>0>end|ggg.|b");

    [TestMethod]
    public void Generators_and_async_functions_bind_parameters_at_their_first_call()
        => Eval("""
            var log = [];
            function* gen(a = log.push('gen default')) { log.push('gen body'); yield a; return 'done'; }
            async function asy(a = log.push('async default')) { log.push('async body'); return a; }
            async function* agen({ x } = {}) { yield x; }
            var it = gen();
            log.push('after gen call');
            var first = it.next();
            var threw = 'no';
            try { agen(null); } catch (e) { threw = e instanceof TypeError; }
            asy();
            log.push('after async call');
            [log.join(), first.value, it.next().value, threw].join('|');
            """)
            .Should().Be("gen default,after gen call,gen body,async default,async body,after async call|1|done|true");

    [TestMethod]
    public void Accessors_methods_and_class_members_work_on_a_late_first_call()
        => Eval("""
            function build(seed) {
                var hidden = seed;
                class Box {
                    #secret = hidden * 2;
                    static created = 0;
                    field = (() => hidden + 1)();
                    constructor() { Box.created++; }
                    get secret() { return this.#secret; }
                    set secret(v) { this.#secret = v + hidden; }
                    static has(o) { return #secret in o; }
                    bump() { hidden++; return this; }
                    *items() { yield hidden; yield this.#secret; }
                }
                return Box;
            }
            var Box = build(5);
            var b = new Box();
            b.secret = 1;
            var other = build(100);
            [b.secret, b.field, Box.has(b), other.has(b), Box.created, [...b.bump().items()], new Box().field].join('|');
            """)
            .Should().Be("6|6|true|false|1|6,6|7");

    [TestMethod]
    public void Direct_eval_in_a_function_first_called_later_reaches_enclosing_bindings()
        => Eval("""
            function outer(param) {
                var local = 'L';
                let lexical = 'X';
                function unrelated() { return 1; }
                return function inner(code) { var own = 'O'; return eval(code); };
            }
            var run = outer('P');
            var deep = (function () { var g = 'G'; return function () { return function (c) { return eval(c); }; }; })()();
            [
                run('param + local + lexical + own'),
                run('local = "L2"; typeof unrelated'),
                run('local'),
                run('var injected = 1; typeof injected'),
                deep('g'),
            ].join('|');
            """)
            .Should().Be("PLXO|function|L2|number|G");

    [TestMethod]
    public void Function_made_inside_a_with_statement_reads_the_object_on_a_late_first_call()
        => Eval("""
            var scope = { a: 1 };
            var a = 'global';
            var read, write;
            with (scope) { read = function () { return a; }; write = function (v) { a = v; }; }
            var before = read();
            write(2);
            delete scope.a;
            [before, scope.a, read()].join();
            """)
            .Should().Be("1,,global");

    [TestMethod]
    public void New_Function_body_and_its_inner_functions_run_on_first_call()
        => Eval("""
            var make = new Function('a', 'b = 2', 'return function () { return a + b + (() => arguments.length)(); };');
            var add = make(1);
            [make.length, add(), make.toString().indexOf('anonymous') > 0].join();
            """)
            .Should().Be("1,3,true");

    [TestMethod]
    public void Error_thrown_on_a_late_first_call_names_the_line_of_the_failing_call()
    {
        const string source = """
            function outer() {
              return function inner() {
                var o = {};
                return o.boom();
              };
            }
            var late = outer();
            var message = '';
            try { late(); } catch (e) { message = e.message; }
            message;
            """;

        Eval(source).Should().Contain("(at 4:");
    }

    [TestMethod]
    public void Uncalled_function_in_strict_code_stays_strict_on_its_first_call()
        => Eval("""
            'use strict';
            function leak() { undeclared = 1; }
            var sloppyThis = function () { return this === undefined; };
            var kind = 'none';
            try { leak(); } catch (e) { kind = e instanceof ReferenceError; }
            [kind, sloppyThis()].join();
            """)
            .Should().Be("true,true");

    // ---- Realms -------------------------------------------------------------

    [TestMethod]
    public void Function_first_called_from_another_realm_runs_in_the_realm_that_made_it()
    {
        var home = new JsRuntime();
        var other = new JsRuntime();
        home.SetGlobal("marker", JsValue.String("home"));
        other.SetGlobal("marker", JsValue.String("other"));
        new JsVm(home).Run(JsCompiler.Compile(new JsParser("""
            var captured = 'c';
            function make() {
                return {
                    probe: function () { return [marker, captured, [] instanceof Array, new.target === undefined].join(); },
                    list: function () { return []; },
                };
            }
            var made = make();
            """).ParseProgram()));
        var made = home.GetGlobal("made").AsObject;
        var otherVm = new JsVm(other);

        var text = AbstractOperations.Call(otherVm, made.Get("probe"), JsValue.Undefined, []);
        var list = AbstractOperations.Call(otherVm, made.Get("list"), JsValue.Undefined, []);

        text.AsString.Should().Be("home,c,true,true");
        ReferenceEquals(list.AsObject.Prototype, home.GetGlobal("Array").AsObject.Get("prototype").AsObject)
            .Should().BeTrue("the array belongs to the realm that made the function");
    }

    [TestMethod]
    public void One_compiled_script_run_in_two_runtimes_gives_each_its_own_functions()
    {
        var chunk = JsCompiler.Compile(new JsParser("""
            var count = 0;
            function bump() { count++; return helper(); }
            function helper() { return { count: count, list: [] }; }
            """).ParseProgram());
        var first = new JsRuntime();
        var second = new JsRuntime();
        new JsVm(first).Run(chunk);
        new JsVm(second).Run(chunk);

        var a1 = AbstractOperations.Call(new JsVm(first), first.GetGlobal("bump"), JsValue.Undefined, []);
        AbstractOperations.Call(new JsVm(first), first.GetGlobal("bump"), JsValue.Undefined, []);
        var b1 = AbstractOperations.Call(new JsVm(second), second.GetGlobal("bump"), JsValue.Undefined, []);

        first.GetGlobal("count").AsNumber.Should().Be(2);
        second.GetGlobal("count").AsNumber.Should().Be(1);
        a1.AsObject.Get("count").AsNumber.Should().Be(1);
        b1.AsObject.Get("count").AsNumber.Should().Be(1);
        ReferenceEquals(first.GetGlobal("bump").AsObject, second.GetGlobal("bump").AsObject).Should().BeFalse();
        ReferenceEquals(b1.AsObject.Prototype, second.GetGlobal("Object").AsObject.Get("prototype").AsObject)
            .Should().BeTrue("each runtime allocates from its own intrinsics");
    }

    // ---- Modules ------------------------------------------------------------

    private sealed class MapHost(Dictionary<string, string> modules) : IModuleHost
    {
        public string? Resolve(string specifier, string? referrer) => modules.ContainsKey(specifier) ? specifier : null;

        public Task<string?> FetchSourceAsync(string resolvedUrl, ModuleType type, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(modules.TryGetValue(resolvedUrl, out var source) ? source : null);
    }

    [TestMethod]
    public void Module_function_first_called_after_evaluation_reads_live_bindings()
    {
        var runtime = new JsRuntime();
        var loader = new ModuleLoader(runtime, new MapHost(new Dictionary<string, string>
        {
            ["dep"] = "export let value = 1; export function set(v) { value = v; } export const later = () => hoisted(); function hoisted() { return value * 10; }",
            ["main"] = "import { value, set, later } from 'dep'; globalThis.read = () => value + ':' + later(); globalThis.set = set;"
                + " globalThis.assign = () => { try { value = 5; } catch (e) { return e instanceof TypeError; } };",
        }));
        runtime.WithActiveVm(() => loader.LoadAndEvaluate("main"));

        var value = new JsVm(runtime).Run(JsCompiler.CompileForEval(
            new JsParser("var before = read(); set(4); [before, read(), assign()].join('|');").ParseProgram()));

        JsValue.ToStringValue(value).Should().Be("1:10|4:40|true");
    }

    [TestMethod]
    public void Error_in_a_module_function_that_never_runs_rejects_the_module()
    {
        var runtime = new JsRuntime();
        var loader = new ModuleLoader(runtime, new MapHost(new Dictionary<string, string>
        {
            ["main"] = "globalThis.moduleRan = true; export function never() { break; }",
        }));

        var load = () => runtime.WithActiveVm(() => loader.LoadAndEvaluate("main"));

        load.Should().Throw<Exception>();
        runtime.GetGlobal("moduleRan").IsUndefined.Should().BeTrue();
    }

    private static string Quote(string text)
        => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
}
