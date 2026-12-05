// SPDX-License-Identifier: Apache-2.0
using BenchmarkDotNet.Attributes;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.JsEngineBench;

/// <summary>
/// Property reads that resolve four prototypes above the receiver, as a DOM
/// wrapper's reads of <c>Node.prototype</c> members do. Each operation runs
/// 800,000 reads: eight read sites in a loop of 100,000 iterations, so that
/// the reads outweigh the loop. The runtime and the loop function are built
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
        "  p['someMethod' + n] = function () { return n; };\n" +
        "  Object.defineProperty(p, 'someAttribute' + n, { get: function () { return n; } });\n" +
        "  return p;\n" +
        "}\n" +
        "function leaf(holder) {\n" +
        "  var o = Object.create(link(link(link(holder, 3), 2), 1));\n" +
        "  o.expando = 0;\n" +
        "  return o;\n" +
        "}\n";

    // The accessor beside the method puts the holder in dictionary mode, as
    // every WebIDL interface prototype is.
    private const string AccessorHolder =
        "Object.defineProperty({ getAttribute: function () { return 3; } }, 'firstChild', { get: function () { return 3; } })";

    private const string DataHolder = "{ getAttribute: function () { return 3; }, firstChild: 3 }";

    private static readonly string ReadFirstChild = Loop("o.firstChild");
    private static readonly string CallGetAttribute = Loop("o.getAttribute()");

    private Case _ownData = null!;
    private Case _oneHopMethod = null!;
    private Case _fourHopData = null!;
    private Case _fourHopAccessor = null!;
    private Case _fourHopMethod = null!;
    private Case _fourHopMethodDataHolder = null!;

    [GlobalSetup]
    public void Setup()
    {
        _ownData = new Case("var o = { expando: 0, firstChild: 3 };\n" + ReadFirstChild);
        _oneHopMethod = new Case("var o = Object.create(" + DataHolder + "); o.expando = 0;\n" + CallGetAttribute);
        _fourHopData = new Case(Leaf + "var o = leaf(" + DataHolder + ");\n" + ReadFirstChild);
        _fourHopAccessor = new Case(Leaf + "var o = leaf(" + AccessorHolder + ");\n" + ReadFirstChild);
        _fourHopMethod = new Case(Leaf + "var o = leaf(" + AccessorHolder + ");\n" + CallGetAttribute);
        _fourHopMethodDataHolder = new Case(Leaf + "var o = leaf(" + DataHolder + ");\n" + CallGetAttribute);
    }

    // The loop runs inside a function so that s, i and o are locals and the
    // property reads are the only lookups in the loop body.
    private static string Loop(string read) =>
        "function run(o) { var s = 0; for (var i = 0; i < 100000; i++) { s += "
        + string.Join(" + ", Enumerable.Repeat(read, 8)) + "; } return s; }";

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
            if (Run().AsNumber != 2400000)
            {
                throw new InvalidOperationException("Benchmark script returned the wrong sum.");
            }
        }

        public JsValue Run() => _vm.Run(_call);
    }
}
