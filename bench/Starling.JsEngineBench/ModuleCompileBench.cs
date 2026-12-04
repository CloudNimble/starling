// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;
using BenchmarkDotNet.Attributes;
using Starling.Js.Bytecode;
using Starling.Js.Parse;

namespace Starling.JsEngineBench;

/// <summary>
/// Parse and compile time of generated modules whose cost grows with one
/// dimension of the source. Compare the two sizes of a shape: linear front-end
/// work takes about four times as long at <c>N = 4000</c> as at <c>N = 1000</c>.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
public class ModuleCompileBench
{
    public enum SourceShape
    {
        /// <summary>N top-level <c>const</c> bindings read from one function.</summary>
        ModuleBindings,

        /// <summary>One function with N <c>let</c> bindings, each read by its own arrow.</summary>
        ClosuresOverLets,

        /// <summary>Functions nested N / 20 deep, with 20 leaf functions per level.</summary>
        NestedFunctions,
    }

    [Params(SourceShape.ModuleBindings, SourceShape.ClosuresOverLets, SourceShape.NestedFunctions)]
    public SourceShape Shape;

    [Params(1000, 4000)]
    public int N;

    private string _src = "";
    private Starling.Js.Ast.Program _program = null!;

    [GlobalSetup]
    public void Setup()
    {
        _src = Build(Shape, N);
        _program = new JsParser(_src).ParseModule();
        JsCompiler.CompileModule(_program, "bench.js");
    }

    [Benchmark]
    public Starling.Js.Ast.Program Parse() => new JsParser(_src).ParseModule();

    [Benchmark]
    public ModuleCompilation Compile() => JsCompiler.CompileModule(_program, "bench.js");

    private static string Build(SourceShape shape, int n)
    {
        var sb = new StringBuilder();
        switch (shape)
        {
            case SourceShape.ModuleBindings:
                for (var i = 0; i < n; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"const t{i} = {i};\n");
                }

                sb.Append("export function sum() { let s = 0;\n");
                for (var i = 0; i < n; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"s += t{i};\n");
                }

                sb.Append("return s; }\n");
                break;
            case SourceShape.ClosuresOverLets:
                sb.Append("export function f(g) {\n");
                for (var i = 0; i < n; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"let v{i} = {i};\n");
                }

                for (var i = 0; i < n; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"g(() => v{i});\n");
                }

                sb.Append("}\n");
                break;
            case SourceShape.NestedFunctions:
                var depth = n / 20;
                sb.Append("export ");
                for (var i = 0; i < depth; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"function f{i}(a{i}) {{ let x{i} = a{i} + 1;\n");
                    for (var k = 0; k < 20; k++)
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"function s{i}_{k}(q) {{ return q + x{i}; }}\n");
                    }
                }

                for (var i = depth - 1; i >= 0; i--)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"return x{i}; }}\n");
                }

                break;
        }

        return sb.ToString();
    }
}
