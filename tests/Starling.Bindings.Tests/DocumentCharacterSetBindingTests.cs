// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#dom-document-characterset", "4.5")]
public sealed class DocumentCharacterSetBindingTests
{
    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-document-characterset", "4.5")]
    public void Getters_return_the_loaded_document_encoding()
    {
        var runtime = BuildEnv("windows-1252");

        Eval(runtime, "result = [document.characterSet, document.charset, document.inputEncoding].join('|');")
            .AsString.Should().Be("windows-1252|windows-1252|windows-1252");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-document-encoding", "4.5")]
    [DataRow("new Document()")]
    [DataRow("document.implementation.createHTMLDocument('t')")]
    [DataRow("document.implementation.createDocument(null, 'x', null)")]
    public void Script_created_documents_are_utf8(string create)
    {
        var runtime = BuildEnv("ISO-8859-2");

        Eval(runtime, $"var d = {create}; result = [d.characterSet, d.charset, d.inputEncoding].join('|');")
            .AsString.Should().Be("UTF-8|UTF-8|UTF-8");
    }

    private static JsRuntime BuildEnv(string encoding)
    {
        var doc = new Document { CharacterSet = encoding };
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        html.AppendChild(doc.CreateElement("head"));
        html.AppendChild(doc.CreateElement("body"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return runtime;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
