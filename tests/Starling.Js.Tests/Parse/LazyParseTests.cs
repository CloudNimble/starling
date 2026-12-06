// SPDX-License-Identifier: Apache-2.0
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using AwesomeAssertions;
using Starling.Js.Ast;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.JsEngineBench;

namespace Starling.Js.Tests.Parse;

/// <summary>
/// A parse that pre-parses function bodies must behave as an eager parse: the
/// same early errors, the same tree once each body is parsed again, and the
/// same results when the code runs.
/// </summary>
[TestClass]
public class LazyParseTests
{
    // ----- Trees -----------------------------------------------------------

    [TestMethod]
    public void Bundle_parses_again_to_the_eager_tree()
    {
        var source = SyntheticBundle.Build(256 * 1024);

        var outcome = CompareTrees(source, module: false);

        outcome.PreParsed.Should().BePositive();
        outcome.Mismatches.Should().BeEmpty();
    }

    [TestMethod]
    public void Corpus_scripts_parse_again_to_the_eager_tree()
    {
        var files = CorpusFiles();
        files.Should().NotBeEmpty();

        var mismatches = new List<string>();
        var preParsed = 0;
        foreach (var file in files)
        {
            var outcome = CompareTrees(File.ReadAllText(file), module: false);
            preParsed += outcome.PreParsed;
            mismatches.AddRange(outcome.Mismatches.Select(m => $"{Path.GetFileName(file)}: {m}"));
        }

        preParsed.Should().BePositive();
        mismatches.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("var f = function () { return function () { return () => { var g = x => { return x; }; return g; }; }; };")]
    [DataRow("var o = { m() { return 1; }, get g() { return 2; }, set s(v) { this.v = v; }, *gen() { yield 1; }, async am() { await 1; } };")]
    [DataRow("class C extends Object { #p = 1; static s = 2; m() { return this.#p; } static { this.t = 3; } get a() { return super.toString; } }")]
    [DataRow("async function* ag() { for await (const x of y) { yield x; } }")]
    [DataRow("function f(a = () => { return a; }, { b, c: [d] } = {}, ...rest) { return [a, b, d, rest]; }")]
    [DataRow("var f = async (a) => { return await a; }; var g = async function () { return () => { return this; }; };")]
    [DataRow("function outer() { return { m() { return () => { return super.x; }; } }; }")]
    [DataRow("function F() { return () => { return new.target; }; }")]
    [DataRow("var f = function () { label: for (;;) { break label; } return /re/g.test('x') ? `t${1}` : 0; };")]
    [DataRow("var f = function () { return ({ a = 1 } = {}) => { return a; }; };")]
    [DataRow("var f = function () { with (o) { return function () { return v; }; } };")]
    public void Snippet_parses_again_to_the_eager_tree(string source)
    {
        var outcome = CompareTrees(source, module: false);

        outcome.PreParsed.Should().BePositive();
        outcome.Mismatches.Should().BeEmpty();
    }

    [TestMethod]
    public void Module_parses_again_to_the_eager_tree()
    {
        const string source = """
            export function f() { return import.meta; }
            export default class { m() { return () => { return this; }; } }
            const g = async () => { await 1; return function () { return arguments; }; };
            export { g };
            """;

        var outcome = CompareTrees(source, module: true);

        outcome.PreParsed.Should().BePositive();
        outcome.Mismatches.Should().BeEmpty();
    }

    // ----- Early errors inside functions that never run --------------------

    [TestMethod]
    [DataRow("var f = function () { let a; let a; };")]
    [DataRow("var f = function () { 'use strict'; with (o) {} };")]
    [DataRow("var f = function () { break; };")]
    [DataRow("var f = function () { continue; };")]
    [DataRow("var f = function () { for (;;) { continue missing; } };")]
    [DataRow("var f = function () { L: L: ; };")]
    [DataRow("var f = function () { 1 = 2; };")]
    [DataRow("var f = function () { a?.b = 1; };")]
    [DataRow("var f = function () { 'use strict'; var eval; };")]
    [DataRow("var f = function (a, a) { 'use strict'; };")]
    [DataRow("var f = function (a = 1) { 'use strict'; };")]
    [DataRow("var f = function () { 'use strict'; return 010; };")]
    [DataRow("var f = function () { return /a/gg; };")]
    [DataRow("var f = function () { const a; };")]
    [DataRow("var f = function () { let let = 1; };")]
    [DataRow("var f = function () { for (let a of b) { var a; } };")]
    [DataRow("var f = function () { ({ a = 1 }); };")]
    [DataRow("var f = function () { super.x; };")]
    [DataRow("var f = () => { new.target; };")]
    [DataRow("var f = function* () { var g = function* (a = yield) {}; };")]
    [DataRow("var f = async function () { var g = async function (a = await 1) {}; };")]
    [DataRow("var f = function () { 'use strict'; if (1) function g() {} };")]
    [DataRow("var f = function () { 'use strict'; l: function g() {} };")]
    [DataRow("var f = function () { 'use strict'; delete x; };")]
    [DataRow("var f = a => { 'use strict'; delete a; };")]
    [DataRow("var f = (a, b) => { let a; };")]
    [DataRow("class C { m() { return this.#missing; } }")]
    [DataRow("class C { #p; m() { return function () { return this.#q; }; } }")]
    [DataRow("class C { #p; m() { delete this.#p; } }")]
    [DataRow("class C { m() { super(); } }")]
    [DataRow("class C { x = () => { return arguments; }; }")]
    [DataRow("var o = { m() { return function () { super.x; }; } };")]
    [DataRow("var f = function () { var x = { get a(b) { return 1; } }; };")]
    public void Early_error_inside_an_uncalled_function_matches_eager(string source)
    {
        var eager = CompileOutcome(source, lazy: false);
        var lazy = CompileOutcome(source, lazy: true);

        eager.Should().StartWith("error ");
        lazy.Should().Be(eager);
    }

    [TestMethod]
    public void Valid_uncalled_functions_compile_in_both_modes()
    {
        const string source = """
            var f = function () { let a; { let a; } return a; };
            class C { #p; m() { return () => { return this.#p; }; } static n(o) { return #p in o; } }
            var g = function () { 'use strict'; return 0o10; };
            """;

        CompileOutcome(source, lazy: true).Should().Be("ok");
        CompileOutcome(source, lazy: false).Should().Be("ok");
    }

    // ----- Behaviour of functions parsed again at their first call ---------

    [TestMethod]
    [DataRow("function f() { return x; } let r; try { f(); } catch (e) { r = e.constructor.name; } let x = 1; globalThis.__r = r + ':' + f();")]
    [DataRow("var o = { v: 'o' }; var g; with (o) { g = function () { return v; }; } o.v = 'p'; globalThis.__r = g();")]
    [DataRow("function mk() { var secret = 's'; return function (code) { return eval(code); }; } globalThis.__r = mk()('secret + typeof mk');")]
    [DataRow("var x = 'outer'; function f(a = () => x) { var x = 'inner'; return a() + x; } globalThis.__r = f();")]
    [DataRow("class C { #p = 'priv'; f = () => { return this.#p; }; m() { const read = o => { return o.#p; }; return read(this); } } var c = new C(); globalThis.__r = c.f() + c.m();")]
    [DataRow("function f(a) { arguments[0] = 'changed'; return a; } function g(a) { 'use strict'; arguments[0] = 'changed'; return a; } globalThis.__r = f('orig') + g('orig');")]
    [DataRow("function* g() { var x = yield 1; yield x * 2; } var it = g(); it.next(); globalThis.__r = it.next(21).value;")]
    [DataRow("async function f() { var v = await 'v'; return v + (await Promise.resolve('w')); } f().then(v => { globalThis.__r = v; });")]
    [DataRow("var o = { v: 1, m() { var a = () => { return this.v; }; return a(); } }; globalThis.__r = o.m();")]
    [DataRow("function F() { return new.target === F; } globalThis.__r = String(new F() instanceof F) + F();")]
    [DataRow("class A { m() { return 'A'; } } class B extends A { m() { var f = () => { return super.m(); }; return f() + 'B'; } } globalThis.__r = new B().m();")]
    [DataRow("function outer() { var v = 1; function inner() { return v; } v = 2; return inner(); } globalThis.__r = outer();")]
    [DataRow("function fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); } globalThis.__r = fib(15);")]
    [DataRow("var f = function (a) { var g = function () { return arguments.length + a; }; return g(1, 2); }; globalThis.__r = f(10);")]
    [DataRow("var f = function () { var e = 'local'; return [eval('e'), (0, eval)('typeof e')]; }; globalThis.__r = f().join();")]
    [DataRow("var f = () => { return () => { return typeof arguments; }; }; globalThis.__r = f()();")]
    [DataRow("globalThis.__r = new Function('a', 'return function () { return a * 2; }')(21)();")]
    [DataRow("var f = function () { return eval('(function () { var q = 3; return function () { return q; }; })()')(); }; globalThis.__r = f();")]
    [DataRow("var f = function () { for (let i = 0, fs = []; ; i++) { fs.push(() => { return i; }); if (i === 2) { return fs.map(g => g()).join(); } } }; globalThis.__r = f();")]
    [DataRow("var f = function () { try { throw 1; } catch (e) { return () => { return e; }; } }; globalThis.__r = f()();")]
    [DataRow("var f = function () { var o = { a: 1 }; with (o) { return function () { a = 2; return o.a; }; } }; globalThis.__r = f()();")]
    public void Function_parsed_at_first_call_gives_the_eager_result(string source)
    {
        var eager = Run(source, lazy: false);
        var lazy = Run(source, lazy: true);

        eager.Should().NotStartWith("threw ");
        lazy.Should().Be(eager);
    }

    [TestMethod]
    public void Function_text_name_and_length_match_eager()
    {
        const string source = """
            function foo(a, b) { /* c */ return 1 }
            var bar = async (x, y = 1) => { return x; };
            var o = { get g() { return 1; }, *gen(a) { yield a; } };
            class K { static m(a, b, c) { return 1; } }
            globalThis.__r = [foo, bar, Object.getOwnPropertyDescriptor(o, 'g').get, o.gen, K.m]
                .map(f => f.name + '/' + f.length + '/' + f.toString()).join('|');
            """;

        Run(source, lazy: true).Should().Be(Run(source, lazy: false));
    }

    [TestMethod]
    public void Error_positions_match_eager()
    {
        const string source = "var thrower = function () {\n  var x = 1;\n  throw new Error('boom');\n};\n"
            + "var nul = function () {\n\n    return null.x;\n};\n"
            + "var r = [];\n"
            + "try { thrower(); } catch (e) { r.push(e.stack); }\n"
            + "try { nul(); } catch (e) { r.push(e.message, e.stack); }\n"
            + "globalThis.__r = r.join('|');";

        var eager = Run(source, lazy: false);

        eager.Should().Contain("3:");
        Run(source, lazy: true).Should().Be(eager);
    }

    [TestMethod]
    public void Bundle_runs_with_the_eager_result()
    {
        var source = SyntheticBundle.Build(256 * 1024) + "globalThis.__r = globalThis.__bundleReady;";

        var eager = Run(source, lazy: false);

        eager.Should().NotStartWith("threw ");
        Run(source, lazy: true).Should().Be(eager);
    }

    [TestMethod]
    public void Threads_racing_on_a_first_call_get_one_compiled_body()
    {
        const string source = "globalThis.f = function () { var a = 1; return function () { return a; }; };";
        var runtime = new JsRuntime();
        new JsVm(runtime).Run(JsCompiler.Compile(Parse(source, lazy: true, module: false), "<t>"));
        var function = (JsFunction)runtime.GetGlobal("f").AsObject;

        using var start = new Barrier(8);
        var chunks = new Chunk[8];
        var threads = Enumerable.Range(0, 8).Select(i => new Thread(() =>
        {
            start.SignalAndWait();
            chunks[i] = function.Code.Chunk;
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());

        chunks.Should().OnlyContain(c => ReferenceEquals(c, chunks[0]));
    }

    // ----- Helpers ---------------------------------------------------------

    private static Starling.Js.Ast.Program Parse(string source, bool lazy, bool module)
    {
        var parser = new JsParser(source) { PreParseFunctions = lazy };
        return module ? parser.ParseModule() : parser.ParseProgram();
    }

    private static string CompileOutcome(string source, bool lazy)
    {
        try
        {
            JsCompiler.Compile(Parse(source, lazy, module: false), "<t>");
            return "ok";
        }
        catch (JsParseException ex)
        {
            return $"error {ex.GetType().Name}: {ex.Reason} at {ex.Position} ({ex.Position.Offset})";
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            return $"error {ex.GetType().Name}: {ex.Message}";
        }
    }

    private static string Run(string source, bool lazy)
    {
        try
        {
            var runtime = new JsRuntime();
            new JsVm(runtime).Run(JsCompiler.Compile(Parse(source, lazy, module: false), "<t>"));
            return JsValue.ToStringValue(runtime.GetGlobal("__r"));
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            return $"threw {ex.GetType().Name}: {ex.Message}";
        }
    }

    private static string[] CorpusFiles()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Starling.slnx")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("Could not locate Starling.slnx walking up from the test binary.");
        }

        return
        [
            .. Directory.GetFiles(Path.Combine(dir.FullName, "testdata", "sites", "github", "assets"), "*.js"),
            .. Directory.GetFiles(Path.Combine(dir.FullName, "bench", "Starling.JsEngineBench", "Scripts"), "*.js"),
        ];
    }

    private sealed record TreeComparison(int PreParsed, IReadOnlyList<string> Mismatches);

    /// <summary>Parse eagerly and with pre-parsing, then compare the trees
    /// after parsing each pre-parsed body again. Each pre-parsed body's
    /// recorded facts must equal the facts of its parsed statements.</summary>
    private static TreeComparison CompareTrees(string source, bool module)
    {
        var eager = new CanonicalTree();
        eager.Write(Parse(source, lazy: false, module));
        var lazy = new CanonicalTree();
        lazy.Write(Parse(source, lazy: true, module));

        var mismatches = new List<string>(lazy.Mismatches);
        var e = eager.Text;
        var l = lazy.Text;
        if (e != l)
        {
            var at = 0;
            while (at < e.Length && at < l.Length && e[at] == l[at])
            {
                at++;
            }

            var from = Math.Max(0, at - 120);
            mismatches.Add($"trees differ at {at}: eager …{e[from..Math.Min(e.Length, at + 120)]}… lazy …{l[from..Math.Min(l.Length, at + 120)]}…");
        }

        return new TreeComparison(lazy.PreParsed, mismatches);
    }

    /// <summary>Writes a tree as text, with each pre-parsed body replaced by
    /// the tree that parsing it again gives.</summary>
    private sealed class CanonicalTree
    {
        private readonly StringBuilder _text = new();

        public string Text => _text.ToString();

        public int PreParsed { get; private set; }

        public List<string> Mismatches { get; } = [];

        public void Write(object? value)
        {
            switch (value)
            {
                case null:
                    _text.Append("null");
                    return;
                case string s:
                    _text.Append('"').Append(s).Append('"');
                    return;
                case double d:
                    _text.Append(d.ToString("R", CultureInfo.InvariantCulture));
                    return;
                case PreParsedFunctionBody preParsed:
                    var block = JsParser.ParseBody(preParsed);
                    PreParsed++;
                    Write(preParsed.Context.IsArrow ? block : new ParsedFunctionBody(block));
                    return;
                case AstNode node:
                    CheckFacts(node);
                    WriteNode(node);
                    return;
                case IEnumerable items:
                    _text.Append('[');
                    foreach (var item in items)
                    {
                        Write(item);
                        _text.Append(',');
                    }

                    _text.Append(']');
                    return;
                default:
                    _text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
            }
        }

        private void WriteNode(AstNode node)
        {
            var type = node.GetType();
            _text.Append(type.Name).Append('{');
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                _text.Append(property.Name).Append('=');
                Write(property.GetValue(node));
                _text.Append(';');
            }

            _text.Append('}');
        }

        private void CheckFacts(AstNode node)
        {
            (IReadOnlyList<Expression>? parameters, AstNode? body) = node switch
            {
                FunctionDeclaration fd => (fd.Params, fd.Body),
                FunctionExpression fe => (fe.Params, fe.Body),
                MethodDefinition md => (md.Params, md.Body),
                ArrowFunctionExpression arrow => (arrow.Params, arrow.Body),
                _ => (null, null),
            };
            if (parameters is null || body is not PreParsedFunctionBody preParsed)
            {
                return;
            }

            var statements = JsParser.ParseBody(preParsed).Body;
            var facts = new CaptureAnalysis().Describe(parameters, statements);
            var recorded = preParsed.Outcome.Facts;
            if (!facts.FreeNames.SetEquals(recorded.FreeNames) || facts.CallsEval != recorded.CallsEval)
            {
                Mismatches.Add($"capture facts differ at {preParsed.Start}");
            }

            if (!JsCompiler.CanCompileLater(parameters, statements, out var freePrivateNames)
                || !freePrivateNames.ToHashSet().SetEquals(preParsed.Outcome.FreePrivateNames))
            {
                Mismatches.Add($"early-error facts differ at {preParsed.Start}");
            }

            if (preParsed.Context.IsArrow && preParsed.Outcome.Arrow != CaptureAnalysis.DescribeArrowBody(statements))
            {
                Mismatches.Add($"arrow facts differ at {preParsed.Start}");
            }
        }
    }
}
