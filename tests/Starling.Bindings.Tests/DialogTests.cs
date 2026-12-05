// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §4.11.4 the dialog element through script.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#the-dialog-element", "4.11.4")]
public sealed class DialogTests
{
    private const string Err = "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n";

    [SpecFact]
    public void Show_and_showModal_check_the_dialog_state()
    {
        var runtime = BuildEnv("<dialog id=d></dialog><dialog id=p popover></dialog>");
        Eval(runtime, Err + """
            const d = document.getElementById('d'), p = document.getElementById('p');
            const out = [d.closedBy];
            d.show();
            out.push(d.open, d.matches(':modal'), err(() => d.show()), err(() => d.showModal()));
            d.close();
            d.showModal();
            out.push(d.open, d.matches(':modal'), d.closedBy, err(() => d.showModal()), err(() => d.show()));
            d.closedBy = 'ANY';
            out.push(d.closedBy, d.getAttribute('closedby'));
            d.removeAttribute('open');
            out.push(d.matches(':modal'));
            out.push(err(() => document.createElement('dialog').showModal()));
            p.showPopover();
            out.push(err(() => p.showModal()));
            p.hidePopover();
            p.showModal();
            out.push(err(() => p.showPopover()), p.matches(':popover-open'));
            result = out.join();
        """).AsString.Should().Be(
            "none,true,false,none,InvalidStateError,true,true,closerequest,none,InvalidStateError,any,ANY,false,InvalidStateError,InvalidStateError,InvalidStateError,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#close-the-dialog", "4.11.4")]
    public void Close_sets_the_return_value_and_fires_close_later()
    {
        var runtime = BuildEnv("<dialog id=d></dialog>");
        Eval(runtime, """
            const d = document.getElementById('d');
            var log = [];
            for (const type of ['beforetoggle', 'toggle']) {
              d.addEventListener(type, e => log.push(`${type}:${e.oldState}>${e.newState}:${e.cancelable}`));
            }
            d.addEventListener('close', e => log.push(`close:${d.returnValue}:${e.cancelable}`));
            d.showModal();
            d.close('done');
            d.close('again');
            log.push(`sync:${d.open}:${d.returnValue}`);
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = log.join(' ');").AsString.Should().Be(
            "beforetoggle:closed>open:true beforetoggle:open>closed:false sync:false:done toggle:closed>closed:false close:done:false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#dom-dialog-requestclose", "4.11.4")]
    public void RequestClose_fires_a_cancelable_cancel_event()
    {
        var runtime = BuildEnv("<dialog id=d></dialog>");
        Eval(runtime, """
            const d = document.getElementById('d');
            var keep = true;
            const out = [];
            d.addEventListener('cancel', e => { out.push(e.cancelable); if (keep) { e.preventDefault(); } });
            d.requestClose('x');
            d.show();
            d.requestClose('x');
            out.push(d.open, d.returnValue);
            keep = false;
            d.requestClose('y');
            out.push(d.open, d.returnValue);
            result = out.join();
        """).AsString.Should().Be("true,true,,true,false,y");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#form-submission-algorithm", "4.10.21.3")]
    public void A_dialog_method_form_closes_its_dialog_with_the_submitter_value()
    {
        var runtime = BuildEnv("""
            <dialog id=d><form method=dialog><button id=ok value=ok>OK</button></form>
            <form><button id=alt formmethod=dialog value=alt>Alt</button></form></dialog>
            """);
        Eval(runtime, """
            const d = document.getElementById('d');
            var submits = 0;
            document.addEventListener('submit', () => submits++);
            d.showModal();
            document.getElementById('ok').click();
            const out = [d.open, d.returnValue];
            d.show();
            document.getElementById('alt').click();
            out.push(d.open, d.returnValue, submits);
            result = out.join();
        """).AsString.Should().Be("false,ok,false,alt,2");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#dom-dialog-showmodal", "4.11.4")]
    public void A_beforetoggle_handler_that_reopens_the_dialog_is_bounded()
    {
        var runtime = BuildEnv("<dialog id=d></dialog>");
        Eval(runtime, Err + """
            const d = document.getElementById('d');
            var depth = 0;
            d.addEventListener('beforetoggle', e => { if (e.newState === 'open') { depth++; d.showModal(); } });
            const error = err(() => d.showModal());
            result = [error, d.open, d.matches(':modal'), depth > 1].join();
        """).AsString.Should().Be("none,true,true,true");
    }

    // -- helpers ---------------------------------------------------------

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
