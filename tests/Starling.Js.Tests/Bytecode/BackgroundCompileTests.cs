// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Modules;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Js.Tests.Bytecode;

/// <summary>
/// Code compiled on a background thread runs as code compiled on the thread
/// that runs it, and fails the same way.
/// </summary>
[TestClass]
public class BackgroundCompileTests
{
    private static readonly string Padding = "/* " + new string('p', BackgroundCompile.MinBackgroundLength) + " */\n";

    private static string RunForGlobal(Chunk chunk, string name)
    {
        var runtime = new JsRuntime();
        new JsVm(runtime).Run(chunk);
        return JsValue.ToStringValue(runtime.GetGlobal(name));
    }

    [TestMethod]
    public void A_script_compiled_in_the_background_runs_with_its_name_and_result()
    {
        var source = Padding + """
            function where() { var o = {}; Error.captureStackTrace(o); return o.stack; }
            var total = 0;
            for (var i = 0; i < 10; i++) { total += i; }
            globalThis.result = total + ':' + where().includes('bundle.js');
            """;

        var chunk = BackgroundCompile.Script(new ParsedSourceCache(1 << 24), source, "bundle.js", CancellationToken.None).Take();

        RunForGlobal(chunk, "result").Should().Be("45:true");
    }

    [TestMethod]
    public void Many_scripts_compiled_at_once_each_give_their_own_result()
    {
        var cache = new ParsedSourceCache(1 << 24);
        var pending = Enumerable.Range(0, 16)
            .Select(i => BackgroundCompile.Script(cache, Padding + $"globalThis.r = {i} * 3;", $"s{i}.js", CancellationToken.None))
            .ToList();

        var results = pending.Select(p => RunForGlobal(p.Take(), "r")).ToList();

        results.Should().Equal(Enumerable.Range(0, 16).Select(i => (i * 3).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [TestMethod]
    public void A_script_that_does_not_parse_throws_the_error_a_direct_parse_throws()
    {
        var source = Padding + "var ok = 1;\nvar broken = (1 + ;\n";
        var direct = FluentActions.Invoking(() => new JsParser(source).ParseProgram()).Should().Throw<JsParseException>().Which;

        var pending = BackgroundCompile.Script(new ParsedSourceCache(1 << 24), source, "bad.js", CancellationToken.None);

        var background = FluentActions.Invoking(pending.Take).Should().Throw<JsParseException>().Which;
        background.Message.Should().Be(direct.Message);
        background.Position.Should().Be(direct.Position);
    }

    [TestMethod]
    public void A_short_script_compiles_on_the_thread_that_takes_it()
    {
        var pending = BackgroundCompile.Script(new ParsedSourceCache(1 << 24), "globalThis.short = 'yes';", "short.js", CancellationToken.None);

        RunForGlobal(pending.Take(), "short").Should().Be("yes");
    }

    [TestMethod]
    public void Compiled_code_goes_to_one_caller()
    {
        var pending = BackgroundCompile.Script(new ParsedSourceCache(1 << 24), Padding + "globalThis.once = 1;", "once.js", CancellationToken.None);

        pending.Take();

        FluentActions.Invoking(pending.Take).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void A_compile_cancelled_before_it_is_taken_throws_only_when_taken()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var pending = BackgroundCompile.Script(new ParsedSourceCache(1 << 24), Padding + "var never = (;", "x.js", cancel.Token);

        FluentActions.Invoking(pending.Take).Should().Throw<OperationCanceledException>();
    }

    [TestMethod]
    public void A_module_graph_compiled_in_the_background_links_and_runs()
    {
        var modules = new Dictionary<string, string>
        {
            ["a"] = Padding + "import { b } from 'b'; globalThis.out = 'a' + b;",
            ["b"] = Padding + "import { c } from 'c'; export const b = 'b' + c;",
            ["c"] = Padding + "export const c = 'c';",
        };
        var runtime = new JsRuntime { SourceCache = new ParsedSourceCache(1 << 24) };
        var loader = new ModuleLoader(runtime, new MapHost(modules));

        runtime.WithActiveVm(() => loader.LoadAndEvaluate("a"));

        JsValue.ToStringValue(runtime.GetGlobal("out")).Should().Be("abc");
    }

    [TestMethod]
    public void A_module_that_does_not_parse_fails_its_import_with_a_SyntaxError()
    {
        var modules = new Dictionary<string, string>
        {
            ["main"] = Padding + "import { x } from 'bad';",
            ["bad"] = Padding + "export const x = ;",
        };
        var runtime = new JsRuntime();
        var loader = new ModuleLoader(runtime, new MapHost(modules));

        var thrown = FluentActions.Invoking(() => runtime.WithActiveVm(() => loader.LoadAndEvaluate("main")))
            .Should().Throw<JsParseException>().Which;

        thrown.Position.Line.Should().Be(2);
    }

    private sealed class MapHost(Dictionary<string, string> modules) : IModuleHost
    {
        public string? Resolve(string specifier, string? referrer) => modules.ContainsKey(specifier) ? specifier : null;

        public Task<string?> FetchSourceAsync(string resolvedUrl, ModuleType type, CancellationToken cancellationToken) =>
            Task.Run(() => modules.TryGetValue(resolvedUrl, out var source) ? source : null, cancellationToken);
    }
}
