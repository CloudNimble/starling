// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.JsEngineBench;

/// <summary>
/// Start-up cost of a large bundle: parse, compile of the top-level code,
/// compile from a cached syntax tree, and running the top-level code. See
/// <see cref="SyntheticBundle"/>.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
public class BundleStartupBench
{
    [Params(512 * 1024, 2 * 1024 * 1024)]
    public int Characters;

    private string _src = "";
    private Starling.Js.Ast.Program _program = null!;

    [GlobalSetup]
    public void Setup()
    {
        _src = SyntheticBundle.Build(Characters);
        _program = new JsParser(_src) { PreParseFunctions = true }.ParseProgram();
        JsCompiler.Compile(_program, "bundle.js");
    }

    [Benchmark]
    public Starling.Js.Ast.Program Parse() => new JsParser(_src) { PreParseFunctions = true }.ParseProgram();

    /// <summary>Compiles a tree that was compiled before, as a reload of a
    /// cached tree does.</summary>
    [Benchmark]
    public Chunk Compile() => JsCompiler.Compile(_program, "bundle.js");

    [Benchmark]
    public Chunk ParseAndCompile() => JsCompiler.Compile(new JsParser(_src) { PreParseFunctions = true }.ParseProgram(), "bundle.js");

    [Benchmark]
    public JsValue CompileAndRun() => new JsVm(new JsRuntime()).Run(JsCompiler.Compile(_program, "bundle.js"));

    /// <summary>Passes in one process. The first is cold, as a page's first
    /// load sees it. Prints milliseconds.</summary>
    public static int RunOnce(string[] args)
    {
        var characters = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 2 * 1024 * 1024;
        var passes = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 5;
        using var peak = new PeakMemory();
        var src = SyntheticBundle.Build(characters);
        var cache = new ParsedSourceCache(long.MaxValue);
        cache.ParseScript(src);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"bundle: {src.Length:N0} characters, cache entry {cache.HeldBytes / (1024.0 * 1024):F1} MiB ({(double)cache.HeldBytes / src.Length:F1} bytes per character)"));
        var parse = new List<double>();
        var compile = new List<double>();
        var recompile = new List<double>();
        var run = new List<double>();
        for (var pass = 0; pass < passes; pass++)
        {
            var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            var pauseBefore = GC.GetTotalPauseDuration();
            var sw = Stopwatch.StartNew();
            var program = new JsParser(src) { PreParseFunctions = true }.ParseProgram();
            parse.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            var chunk = JsCompiler.Compile(program, "bundle.js");
            compile.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            new JsVm(new JsRuntime()).Run(chunk);
            run.Add(sw.Elapsed.TotalMilliseconds);
            var allocated = (GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore) / (1024.0 * 1024);
            var pause = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds;
            sw.Restart();
            JsCompiler.Compile(program, "bundle.js");
            recompile.Add(sw.Elapsed.TotalMilliseconds);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"pass {pass}: parse {parse[^1]:F0} ms, compile {compile[^1]:F0} ms, run {run[^1]:F0} ms, allocated {allocated:F0} MiB, GC pause {pause:F0} ms, compile again {recompile[^1]:F0} ms"));
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"peak working set {peak.Peak / (1024.0 * 1024):F0} MiB"));
        return 0;
    }
}
