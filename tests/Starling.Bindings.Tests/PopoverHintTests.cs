// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The hint state of the popover attribute and its own stack.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#attr-popover-hint", "6.12")]
public sealed class PopoverHintTests
{
    private const string Open = """
        function open() {
          return Array.prototype.filter.call(document.querySelectorAll('[popover]'), function (e) { return e.matches(':popover-open'); })
            .map(function (e) { return e.id; }).join(' ') || '-';
        }

        """;

    [SpecFact]
    public void A_hint_closes_other_hints_but_not_auto_popovers()
    {
        var runtime = BuildEnv("""
            <div id=a popover>a</div>
            <div id=h1 popover=hint>1</div>
            <div id=h2 popover=HINT>2</div>
            """);

        Eval(runtime, Open + """
            var seen = [document.getElementById('h1').popover, document.getElementById('h2').popover];
            document.getElementById('a').showPopover();
            document.getElementById('h1').showPopover();
            seen.push(open());
            document.getElementById('h2').showPopover();
            seen.push(open());
            document.getElementById('a').hidePopover();
            seen.push(open());
            result = seen.join('|');
            """).AsString.Should().Be("hint|hint|a h1|a h2|h2");
    }

    [SpecFact]
    public void An_unrelated_auto_popover_closes_the_hints()
    {
        var runtime = BuildEnv("""
            <div id=a popover>a</div>
            <div id=h popover=hint>h</div>
            <div id=b popover>b</div>
            """);

        Eval(runtime, Open + """
            document.getElementById('a').showPopover();
            document.getElementById('h').showPopover();
            document.getElementById('b').showPopover();
            result = open();
            """).AsString.Should().Be("b");
    }

    [SpecFact]
    public void A_hint_inside_an_auto_popover_closes_with_it_and_keeps_it_open()
    {
        var runtime = BuildEnv("""
            <div id=a popover>a<div id=h popover=hint>h<div id=inner popover>i</div></div></div>
            <div id=other popover=hint>o</div>
            """);

        Eval(runtime, Open + """
            var seen = [];
            document.getElementById('a').showPopover();
            document.getElementById('h').showPopover();
            seen.push(open());
            document.getElementById('inner').showPopover();
            seen.push(open());
            document.getElementById('a').hidePopover();
            seen.push(open());
            result = seen.join('|');
            """).AsString.Should().Be("a h|a h inner|-");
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
