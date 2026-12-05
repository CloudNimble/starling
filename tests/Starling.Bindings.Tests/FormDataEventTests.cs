// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The formdata event of constructing the entry list, and the
/// FormDataEvent interface.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#constructing-the-form-data-set", "4.10.21.6")]
public sealed class FormDataEventTests
{
    private const string Err = "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n";

    [SpecFact]
    public void Constructing_FormData_fires_formdata_whose_changes_reach_the_entry_list()
    {
        var runtime = BuildEnv("<div id=outer><form id=f><input name=a value=1><input name=b value=2></form></div>");

        Eval(runtime, """
            var f = document.getElementById('f');
            var seen = [];
            document.getElementById('outer').addEventListener('formdata', function (e) {
              seen.push(e.constructor.name, e.bubbles, e.cancelable, e.isTrusted, e.target === f, e.formData instanceof FormData);
              e.formData.delete('b');
              e.formData.append('c', '3');
            });
            var fd = new FormData(f);
            seen.push(Array.from(fd.entries()).map(function (p) { return p.join('='); }).join('&'));
            result = seen.join();
            """).AsString.Should().Be("FormDataEvent,true,false,true,true,true,a=1&c=3");
    }

    [SpecFact]
    public void Constructing_the_entry_list_again_from_formdata_throws_InvalidStateError()
    {
        var runtime = BuildEnv("<form id=f><input name=a value=1></form>");

        Eval(runtime, Err + """
            var f = document.getElementById('f');
            var inner = [];
            f.addEventListener('formdata', function () { inner.push(err(function () { new FormData(f); })); });
            new FormData(f);
            new FormData(f);
            result = inner.join();
            """).AsString.Should().Be("InvalidStateError,InvalidStateError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#the-formdataevent-interface", "4.10.21.7")]
    public void FormDataEvent_requires_formData_and_returns_it()
    {
        var runtime = BuildEnv("");

        Eval(runtime, Err + """
            var fd = new FormData();
            var e = new FormDataEvent('formdata', { formData: fd, bubbles: true });
            result = [e.formData === fd, e.bubbles, e instanceof Event,
              err(function () { new FormDataEvent('formdata'); }),
              err(function () { new FormDataEvent('formdata', { formData: {} }); })].join();
            """).AsString.Should().Be("true,true,true,TypeError,TypeError");
    }

    private static JsRuntime BuildEnv(string bodyMarkup)
    {
        var doc = HtmlParser.Parse("<!doctype html><body>" + bodyMarkup);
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
