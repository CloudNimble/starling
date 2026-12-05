// SPDX-License-Identifier: Apache-2.0
using BenchmarkDotNet.Attributes;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.JsEngineBench;

/// <summary>
/// Property reads that resolve four prototypes above the receiver, as a DOM
/// wrapper's reads of <c>Node.prototype</c> members do. Each case runs
/// 400,000 reads at one site. The runtime and the loop function are built
/// once per case, so an operation measures the loop and not realm startup.
/// <c>OneHop_method</c> and <c>Own_data</c> are the same loop on shorter
/// paths, for comparison.
/// </summary>
[MemoryDiagnoser]
public class PrototypeChainReadBench
{
    // leaf(holder) returns an object with one own property whose fourth
    // prototype is holder. Each prototype between them has an accessor and a
    // method of its own, so it is in dictionary mode as an interface
    // prototype is.
    private const string Leaf =
        "function link(parent, n) {\n" +
        "  var p = Object.create(parent);\n" +
        "  p['method' + n] = function () { return n; };\n" +
        "  Object.defineProperty(p, 'attribute' + n, { get: function () { return n; } });\n" +
        "  return p;\n" +
        "}\n" +
        "function leaf(holder) {\n" +
        "  var o = Object.create(link(link(link(holder, 3), 2), 1));\n" +
        "  o.z = 0;\n" +
        "  return o;\n" +
        "}\n";

    // The accessor beside the method puts the holder in dictionary mode, as
    // every WebIDL interface prototype is.
    private const string AccessorHolder =
        "Object.defineProperty({ m: function () { return 3; } }, 'x', { get: function () { return 3; } })";

    // The loop runs inside a function so that s, i and o are locals and the
    // property read is the only lookup in the loop body.
    private const string ReadX =
        "function run(o) { var s = 0; for (var i = 0; i < 400000; i++) { s += o.x; } return s; }";

    private const string CallM =
        "function run(o) { var s = 0; for (var i = 0; i < 400000; i++) { s += o.m(); } return s; }";

    private Case _ownData = null!;
    private Case _oneHopMethod = null!;
    private Case _fourHopData = null!;
    private Case _fourHopAccessor = null!;
    private Case _fourHopMethod = null!;
    private Case _fourHopMethodDataHolder = null!;

    [GlobalSetup]
    public void Setup()
    {
        _ownData = new Case("var o = { z: 0, x: 3 };\n" + ReadX);
        _oneHopMethod = new Case("var o = Object.create({ m: function () { return 3; } }); o.z = 0;\n" + CallM);
        _fourHopData = new Case(Leaf + "var o = leaf({ x: 3 });\n" + ReadX);
        _fourHopAccessor = new Case(Leaf + "var o = leaf(" + AccessorHolder + ");\n" + ReadX);
        _fourHopMethod = new Case(Leaf + "var o = leaf(" + AccessorHolder + ");\n" + CallM);
        _fourHopMethodDataHolder = new Case(Leaf + "var o = leaf({ m: function () { return 3; } });\n" + CallM);
    }

    [Benchmark]
    public JsValue Own_data() => _ownData.Run();

    [Benchmark]
    public JsValue OneHop_method() => _oneHopMethod.Run();

    [Benchmark]
    public JsValue FourHop_data() => _fourHopData.Run();

    [Benchmark]
    public JsValue FourHop_accessor() => _fourHopAccessor.Run();

    [Benchmark]
    public JsValue FourHop_method() => _fourHopMethod.Run();

    [Benchmark]
    public JsValue FourHop_method_data_holder() => _fourHopMethodDataHolder.Run();

    private sealed class Case
    {
        private readonly JsVm _vm = new(new JsRuntime());
        private readonly Chunk _call = JsCompiler.CompileForEval(new JsParser("run(o);").ParseProgram());

        public Case(string setup)
        {
            _vm.Run(JsCompiler.Compile(new JsParser(setup).ParseProgram()));
            if (Run().AsNumber != 1200000)
            {
                throw new InvalidOperationException("Benchmark script returned the wrong sum.");
            }
        }

        public JsValue Run() => _vm.Run(_call);
    }
}
