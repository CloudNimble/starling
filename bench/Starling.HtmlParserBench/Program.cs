using BenchmarkDotNet.Running;

// Run all parser-comparison benchmarks (pass a --filter to narrow). Mirrors
// bench/Starling.JsEngineBench/Program.cs.
// BenchmarkDotNet 0.15 cannot build a separate benchmark process for .NET 11,
// so every run uses the in-process toolchain.
string[] inProcessArgs = args.Any(static arg => arg is "--inProcess" or "-i") ? args : [.. args, "--inProcess"];
BenchmarkSwitcher.FromAssembly(typeof(Starling.HtmlParserBench.HtmlParserComparisonBench).Assembly).Run(inProcessArgs);
