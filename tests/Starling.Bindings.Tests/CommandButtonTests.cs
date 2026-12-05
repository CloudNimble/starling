// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §6.12.2 command buttons: <c>commandfor</c> and <c>command</c>.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#attr-button-command", "4.10.6")]
public sealed class CommandButtonTests
{
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#dom-button-type", "4.10.6")]
    public void Type_is_button_for_an_auto_state_command_button_and_submit_otherwise()
    {
        var runtime = BuildEnv("""
            <form>
            <button id=plain>p</button>
            <button id=commandfor commandfor=t>c</button>
            <button id=command command=--x>c</button>
            <button id=invalid type=bogus commandfor=t>c</button>
            <button id=submit type=submit commandfor=t>c</button>
            <button id=reset type=reset>r</button>
            </form><div id=t></div>
            """);

        Eval(runtime, """
            result = ['plain', 'commandfor', 'command', 'invalid', 'submit', 'reset']
              .map(function (id) { return document.getElementById(id).type; }).join();
            """).AsString.Should().Be("submit,button,button,button,submit,reset");
    }

    [SpecFact]
    public void Command_reflects_known_custom_and_unknown_values()
    {
        var runtime = BuildEnv("<button id=b commandfor=t>b</button><div id=t></div>");
        Eval(runtime, """
            const b = document.getElementById('b');
            const out = [b.commandForElement === document.getElementById('t'), JSON.stringify(b.command)];
            for (const value of ['SHOW-MODAL', '--Custom', 'bogus', 'toggle-popover']) { b.command = value; out.push(JSON.stringify(b.command)); }
            result = out.join();
        """).AsString.Should().Be("true,\"\",\"show-modal\",\"--Custom\",\"\",\"toggle-popover\"");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#the-commandevent-interface", "6.12.2")]
    public void Buttons_fire_command_events_and_run_built_in_commands()
    {
        var runtime = BuildEnv("""
            <form>
            <button id=open commandfor=d command=show-modal>open</button>
            <button id=close commandfor=d command=close value=v>close</button>
            <button id=custom commandfor=d command=--spin>spin</button>
            <button id=toggle commandfor=p command=toggle-popover>toggle</button>
            <button id=wrong commandfor=x command=toggle-popover>wrong</button>
            </form>
            <dialog id=d></dialog><div id=p popover></div><div id=x></div>
            """);
        Eval(runtime, """
            const $ = id => document.getElementById(id);
            var log = [], cancel = false, submits = 0;
            document.addEventListener('submit', e => { submits++; e.preventDefault(); });
            for (const id of ['d', 'p', 'x']) {
              $(id).addEventListener('command', e => {
                log.push(`${id}:${e.command}:${e.source.id}:${e.cancelable}`);
                if (cancel) { e.preventDefault(); }
              });
            }
            $('open').click(); log.push($('d').matches(':modal'));
            $('close').click(); log.push($('d').open, $('d').returnValue);
            $('custom').click();
            $('toggle').click(); log.push($('p').matches(':popover-open'));
            cancel = true;
            $('toggle').click(); log.push($('p').matches(':popover-open'));
            $('wrong').click();
            log.push(submits);
            result = log.join(' ');
        """).AsString.Should().Be(
            "d:show-modal:open:true true d:close:close:true false v d:--spin:custom:true p:toggle-popover:toggle:true true p:toggle-popover:toggle:true true 0");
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
