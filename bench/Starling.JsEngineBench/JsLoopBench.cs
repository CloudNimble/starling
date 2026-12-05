// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using BenchmarkDotNet.Attributes;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.JsEngineBench;

/// <summary>
/// The JS speed probe loop, compiled in page mode and run on a fresh runtime
/// per invocation. <see cref="GlobalCode"/> keeps the loop's <c>var</c>
/// bindings on the global object; <see cref="FunctionCode"/> runs the same
/// loop with function-local bindings.
/// </summary>
[MemoryDiagnoser]
public class JsLoopBench
{
    private const int Iterations = 300_000;

    private const long Modulus = 1_000_003;

    private static readonly string Loop = string.Create(CultureInfo.InvariantCulture,
        $$"""var t0 = Date.now(), s = 0, o = {}; for (var i = 0; i < {{Iterations}}; i++) { s = (s + i * 7) % {{Modulus}}; if ((i & 1023) === 0) o['k' + (i & 65535)] = s; }""");

    private Chunk _globalChunk = null!;

    private Chunk _functionChunk = null!;

    [GlobalSetup]
    public void Setup()
    {
        _globalChunk = PrepareAndValidate(Loop);
        _functionChunk = PrepareAndValidate("var s = (function () { " + Loop + " return s; })();");
    }

    [Benchmark(Baseline = true)]
    public JsValue GlobalCode() => Run(_globalChunk);

    [Benchmark]
    public JsValue FunctionCode() => Run(_functionChunk);

    private static JsValue Run(Chunk chunk) => new JsVm(new JsRuntime()).Run(chunk);

    // Page-mode compilation discards the completion value, so both forms leave
    // the sum in the global `s`.
    private static Chunk PrepareAndValidate(string source)
    {
        var chunk = JsCompiler.Compile(new JsParser(source).ParseProgram());
        var vm = new JsVm(new JsRuntime());
        vm.Run(chunk);

        var sum = vm.Realm.GlobalObject.Get("s");
        var expected = ExpectedSum();
        if (!sum.IsNumber || sum.AsNumber != expected)
        {
            throw new InvalidOperationException(
                $"Loop sum was {JsValue.ToStringValue(sum)}, expected {expected.ToString(CultureInfo.InvariantCulture)}.");
        }

        return chunk;
    }

    private static long ExpectedSum()
    {
        long s = 0;
        for (long i = 0; i < Iterations; i++)
        {
            s = (s + (i * 7)) % Modulus;
        }

        return s;
    }
}
