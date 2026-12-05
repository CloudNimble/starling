// SPDX-License-Identifier: Apache-2.0
using BenchmarkDotNet.Attributes;
using Starling.Bindings;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Bench;

/// <summary>
/// Free-identifier and property reads on a Window global, as page scripts make
/// them. Each operation runs eight copies of a statement in a loop of 100,000
/// iterations inside a function, so the reads outweigh the loop. The page has
/// 1,000 elements with an id, so a named element read resolves through the
/// Window's named properties. Loops compile to IL unless <c>STARLING_JS_JIT=off</c>
/// is set, which measures the interpreter that an ahead-of-time build runs.
/// </summary>
[MemoryDiagnoser]
[MedianColumn]
public class WindowGlobalReadBench
{
    private JsVm _vm = null!;
    private Chunk _declared = null!;
    private Chunk _inherited = null!;
    private Chunk _unmatchedTypeof = null!;
    private Chunk _namedElement = null!;
    private Chunk _document = null!;
    private Chunk _window = null!;
    private Chunk _location = null!;
    private Chunk _top = null!;
    private Chunk _windowDocument = null!;
    private Chunk _windowThenTop = null!;
    private Chunk _selfDocument = null!;
    private Chunk _globalThisDocument = null!;
    private Chunk _documentBody = null!;
    private Chunk _getElementById = null!;
    private Chunk _documentFromFunction = null!;

    [GlobalSetup]
    public void Setup()
    {
        var document = new Document();
        var html = document.AppendChild(document.CreateElement("html"));
        var body = html.AppendChild(document.CreateElement("body"));
        for (var i = 0; i < 1000; i++)
        {
            var element = (Element)body.AppendChild(document.CreateElement("div"));
            element.Id = "el" + i;
        }

        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, document, Js.Hosting.WindowState.Create("https://example.com/"));
        _vm = new JsVm(runtime);
        _vm.Run(JsCompiler.Compile(new JsParser("var g = 1; function once() { return document; }").ParseProgram()));
        _declared = Case("declared", "g");
        _inherited = Case("inherited", "addEventListener");
        _unmatchedTypeof = Case("unmatchedTypeof", "typeof notThere");
        _namedElement = Case("namedElement", "el500");
        _document = Case("documentRead", "document");
        _window = Case("windowRead", "window");
        _location = Case("locationRead", "location");
        _top = Case("topRead", "top");
        _windowDocument = Case("windowDocument", "window.document");
        _windowThenTop = Case("windowThenTop", "window; x = top");
        _selfDocument = Case("selfDocument", "self.document");
        _globalThisDocument = Case("globalThisDocument", "globalThis.document");
        _documentBody = Case("documentBody", "document.body");
        _getElementById = Case("getElementById", "document.getElementById('el500')");
        _documentFromFunction = Case("documentFromFunction", "once()");
    }

    private Chunk Case(string name, string read)
    {
        var body = string.Join(" ", Enumerable.Repeat("x = " + read + ";", 8));
        _vm.Run(JsCompiler.Compile(new JsParser(
            "function " + name + "() { var x; for (var i = 0; i < 100000; i++) { " + body + " } return x; }").ParseProgram()));
        var call = JsCompiler.CompileForEval(new JsParser(name + "();").ParseProgram());
        if (_vm.Run(call).IsUndefined)
        {
            throw new InvalidOperationException(name + " read undefined.");
        }

        return call;
    }

    [Benchmark(Baseline = true)]
    public JsValue Declared_global() => _vm.Run(_declared);

    [Benchmark]
    public JsValue Inherited_global() => _vm.Run(_inherited);

    [Benchmark]
    public JsValue Unmatched_typeof() => _vm.Run(_unmatchedTypeof);

    [Benchmark]
    public JsValue Named_element() => _vm.Run(_namedElement);

    [Benchmark]
    public JsValue Document_read() => _vm.Run(_document);

    [Benchmark]
    public JsValue Window_read() => _vm.Run(_window);

    [Benchmark]
    public JsValue Location_read() => _vm.Run(_location);

    [Benchmark]
    public JsValue Top_read() => _vm.Run(_top);

    [Benchmark]
    public JsValue Window_dot_document() => _vm.Run(_windowDocument);

    [Benchmark]
    public JsValue Window_then_top() => _vm.Run(_windowThenTop);

    [Benchmark]
    public JsValue Self_dot_document() => _vm.Run(_selfDocument);

    [Benchmark]
    public JsValue GlobalThis_dot_document() => _vm.Run(_globalThisDocument);

    [Benchmark]
    public JsValue Document_body() => _vm.Run(_documentBody);

    [Benchmark]
    public JsValue Get_element_by_id() => _vm.Run(_getElementById);

    [Benchmark]
    public JsValue Document_from_function() => _vm.Run(_documentFromFunction);
}
