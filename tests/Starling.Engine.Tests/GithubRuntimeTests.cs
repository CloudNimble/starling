using System.Text;
using AwesomeAssertions;
using Starling.Bindings;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Net;
namespace Starling.Engine.Tests;

/// <summary>
/// Offline runtime harness for the github.com snapshot (testdata/sites/github):
/// parse the real homepage into the Starling DOM, install the window/DOM
/// bindings (the Starling JS engine), then execute every classic
/// script in document order and capture parse/compile failures separately from
/// runtime throws + console.error. Runs the RUNTIME layer (execution + bindings)
/// on real github code without the live browser.
///
/// <para>The assertion guards the bounded, proven claim: every github bundle
/// PARSES and COMPILES in the engine. Runtime throws are DOCUMENTED (written to
/// RUNTIME_REPORT.txt) rather than asserted — full runtime support for a SPA
/// the size of github is an open-ended capability (event loop, dynamic module
/// imports, the full DOM/Web-API surface) that this harness is built to drive
/// incrementally. Offline, network/dynamic-import driven code paths do not run,
/// so this only exercises eval-time execution.</para>
/// </summary>
[TestClass]
public sealed class GithubRuntimeTests
{
    private static string GithubDir()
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

        return Path.Combine(dir.FullName, "testdata", "sites", "github");
    }

    private static string DescribeException(Exception ex) =>
        ex is JsThrow thrown ? DescribeThrown(thrown) : $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}";

    // The engine's string form of a thrown object is "[object Object]", which
    // hides which error a bundle hit, so read name and message directly.
    private static string DescribeThrown(JsThrow thrown)
    {
        var description = thrown.Value.IsObject
            ? DescribeErrorObject(thrown.Value.AsObject)
            : $"throw {JsValue.ToStringValue(thrown.Value)}";
        var frame = thrown.Location is { } at ? $"{at.Source}:{at.Line}:{at.Column}" : "no frame";
        return $"{description} @ {frame}";
    }

    // GitHub's bundles take Math.random-sampled paths (React profiling loads a
    // lazy chunk on 2% of page loads), and that changes which bundle throws.
    // A fixed-seed generator (mulberry32) keeps the report the same on every run.
    private const string SeededMathRandom = """
        (() => {
            let state = 0x2545f491;
            Math.random = function random() {
                state = (state + 0x6d2b79f5) | 0;
                let t = Math.imul(state ^ (state >>> 15), 1 | state);
                t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
                return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
            };
        })();
        """;

    private static string DescribeErrorObject(JsObject error)
    {
        var name = error.Get("name");
        var message = error.Get("message");
        if (name.IsUndefined && message.IsUndefined)
        {
            return "object without name or message";
        }

        var n = name.IsUndefined ? "Error" : JsValue.ToStringValue(name);
        var m = message.IsUndefined ? "" : JsValue.ToStringValue(message);
        return m.Length == 0 ? n : $"{n}: {m}";
    }

    [TestMethod]
    public void Github_classic_scripts_parse_compile_and_eval()
    {
        var ghDir = GithubDir();
        var doc = HtmlParser.Parse(File.ReadAllText(Path.Combine(ghDir, "index.html")), scriptingEnabled: true);

        var runtime = new JsRuntime();
        var consoleErrors = new List<string>();
        runtime.ConsoleSink = (level, message) => { if (level == "error") { consoleErrors.Add(message); } };

        using var http = new StarlingHttpClient();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("https://github.com/"), new WindowInstallOptions(HttpClient: http));
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(SeededMathRandom).ParseProgram(), "<harness>"));

        var parseCompileFailures = new List<string>();
        var runtimeThrows = new List<string>();
        var ran = 0;

        foreach (var script in doc.GetElementsByTagName("script"))
        {
            var type = script.GetAttribute("type");
            if (type is not (null or "" or "application/javascript" or "text/javascript"))
            {
                continue;
            }

            var src = script.GetAttribute("src");
            var name = src ?? "<inline>";
            string source;
            if (src is null)
            {
                source = script.TextContent ?? "";
            }
            else
            {
                var local = Path.Combine(ghDir, src);
                if (!File.Exists(local))
                {
                    continue;
                }

                source = File.ReadAllText(local);
            }
            if (string.IsNullOrWhiteSpace(source))
            {
                continue;
            }

            Chunk chunk;
            try { chunk = JsCompiler.Compile(new JsParser(source).ParseProgram(), name); }
            catch (Exception ex) { parseCompileFailures.Add($"{name}: {ex.GetType().Name}: {ex.Message.Split('\n')[0]}"); continue; }

            ran++;
            try { new JsVm(runtime).Run(chunk); }
            catch (Exception ex) { runtimeThrows.Add($"{name}: {DescribeException(ex)}"); }
        }

        try { runtime.DrainMicrotasks(); } catch (Exception ex) { runtimeThrows.Add($"<drain>: {DescribeException(ex)}"); }

        var report = new StringBuilder();
        report.AppendLine($"github runtime harness: {ran} scripts evaluated");
        report.AppendLine($"  parse/compile failures: {parseCompileFailures.Count}");
        report.AppendLine($"  eval-time throws: {runtimeThrows.Count}");
        report.AppendLine($"  console.error: {consoleErrors.Count}");
        foreach (var f in parseCompileFailures)
        {
            report.AppendLine("  PARSE/COMPILE " + f);
        }

        foreach (var t in runtimeThrows)
        {
            report.AppendLine("  THROW " + t);
        }

        foreach (var e in consoleErrors.Take(40))
        {
            report.AppendLine("  console.error " + e);
        }

        File.WriteAllText(Path.Combine(ghDir, "RUNTIME_REPORT.txt"), report.ToString());

        // Bounded, proven guard: the engine parses + compiles 100% of github's
        // bundles. (Runtime throws are documented in RUNTIME_REPORT.txt; full
        // runtime support is the open-ended goal this harness drives.)
        parseCompileFailures.Should().BeEmpty(report.ToString());
    }
}
