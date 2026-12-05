// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The dialog and popover focusing steps, focus restore on close,
/// and focus refused to inert elements.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#dialog-focusing-steps", "4.11.4")]
public sealed class DialogPopoverFocusTests
{
    private const string Active = "function active() { return document.activeElement ? document.activeElement.id || document.activeElement.localName : 'null'; }\n";

    [SpecFact]
    public void ShowModal_focuses_the_autofocus_delegate_then_the_first_focusable_then_the_dialog()
    {
        var runtime = BuildEnv("""
            <button id=start>s</button>
            <dialog id=a><button id=a1>1</button><input id=a2 autofocus></dialog>
            <dialog id=b><span>x</span><button id=b1 disabled>1</button><a id=b2 href=#>2</a></dialog>
            <dialog id=c><p>text</p></dialog>
            """);

        Eval(runtime, Active + """
            var seen = [];
            ['a', 'b', 'c'].forEach(function (id) {
              document.getElementById('start').focus();
              var d = document.getElementById(id);
              d.showModal();
              seen.push(active());
              d.close();
              seen.push(active());
            });
            result = seen.join();
            """).AsString.Should().Be("a2,start,b2,start,c,start");
    }

    [SpecFact]
    public void Closing_a_non_modal_dialog_restores_focus_only_from_inside_it()
    {
        var runtime = BuildEnv("""
            <button id=start>s</button><button id=other>o</button>
            <dialog id=d><button id=inner>i</button></dialog>
            """);

        Eval(runtime, Active + """
            var d = document.getElementById('d');
            var seen = [];
            document.getElementById('start').focus();
            d.show();
            seen.push(active());
            d.close();
            seen.push(active());
            d.show();
            document.getElementById('other').focus();
            d.close();
            seen.push(active());
            result = seen.join();
            """).AsString.Should().Be("inner,start,other");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#popover-focusing-steps", "6.12.1")]
    public void An_auto_popover_focuses_only_an_autofocus_element_and_restores_focus_when_hidden()
    {
        var runtime = BuildEnv("""
            <button id=start>s</button>
            <div id=p popover><button id=p1>1</button><button id=p2 autofocus>2</button></div>
            <div id=q popover><button id=q1>1</button></div>
            <div id=m popover=manual><button id=m1 autofocus>1</button></div>
            """);

        Eval(runtime, Active + """
            var seen = [];
            document.getElementById('start').focus();
            document.getElementById('p').showPopover();
            seen.push(active());
            document.getElementById('p').hidePopover();
            seen.push(active());
            document.getElementById('q').showPopover();
            seen.push(active());
            document.getElementById('q').hidePopover();
            document.getElementById('m').showPopover();
            seen.push(active());
            result = seen.join();
            """).AsString.Should().Be("p2,start,start,m1");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#inert-subtrees", "6.3")]
    public void Focus_skips_elements_a_modal_dialog_makes_inert()
    {
        var runtime = BuildEnv("""
            <button id=outside>o</button>
            <dialog id=d><button id=inner>i</button></dialog>
            """);

        Eval(runtime, Active + """
            var d = document.getElementById('d');
            d.showModal();
            document.getElementById('outside').focus();
            var seen = [active()];
            d.close();
            document.getElementById('outside').focus();
            seen.push(active());
            result = seen.join();
            """).AsString.Should().Be("inner,outside");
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
