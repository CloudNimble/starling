// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §6.12 the popover attribute through script.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#the-popover-attribute", "6.12")]
public sealed class PopoverTests
{
    private const string Err = "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n";

    [SpecFact]
    public void Popover_reflects_the_attribute_state()
    {
        var runtime = BuildEnv("<div id=p></div>");
        Eval(runtime, """
            const p = document.getElementById('p');
            const out = [p.popover];
            for (const value of ['', 'AUTO', 'manual', 'hint', 'bogus']) { p.setAttribute('popover', value); out.push(p.popover); }
            p.popover = null;
            out.push(p.hasAttribute('popover'));
            p.popover = 'Manual';
            out.push(p.getAttribute('popover'));
            result = out.join();
        """).AsString.Should().Be(",auto,auto,manual,manual,manual,false,Manual");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#dom-showpopover", "6.12.1")]
    public void Show_and_hide_check_the_element_and_set_popover_open()
    {
        var runtime = BuildEnv("<div id=p popover></div><div id=n></div>");
        Eval(runtime, Err + """
            const p = document.getElementById('p');
            const detached = document.createElement('div');
            detached.popover = 'auto';
            const out = [
              err(() => document.getElementById('n').showPopover()),
              err(() => detached.showPopover()),
              err(() => p.hidePopover()),
              p.matches(':popover-open'),
            ];
            p.showPopover();
            out.push(p.matches(':popover-open'), err(() => p.showPopover()), err(() => p.showPopover({ source: {} })));
            p.hidePopover();
            out.push(p.matches(':popover-open'));
            out.push(p.togglePopover(), p.togglePopover(true), p.togglePopover({ force: false }), p.togglePopover(false));
            result = out.join();
        """).AsString.Should().Be(
            "NotSupportedError,InvalidStateError,none,false,true,none,TypeError,false,true,true,false,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#queue-a-popover-toggle-event-task", "6.12.1")]
    public void Beforetoggle_can_cancel_a_show_and_toggle_events_coalesce()
    {
        var runtime = BuildEnv("<div id=p popover></div><button id=b>b</button>");
        Eval(runtime, """
            const p = document.getElementById('p');
            var log = [];
            var cancel = true;
            p.addEventListener('beforetoggle', e => {
              log.push(`before:${e.oldState}>${e.newState}:${e.cancelable}:${e.source ? e.source.id : ''}`);
              if (cancel) { e.preventDefault(); }
            });
            p.addEventListener('toggle', e => log.push(`toggle:${e.oldState}>${e.newState}:${e.source ? e.source.id : ''}`));
            p.showPopover({ source: document.getElementById('b') });
            log.push(p.matches(':popover-open'));
            cancel = false;
            p.showPopover({ source: document.getElementById('b') });
            p.hidePopover();
            p.showPopover();
            log.push('sync-end');
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = log.join(' ');").AsString.Should().Be(
            "before:closed>open:true:b false before:closed>open:true:b before:open>closed:false: before:closed>open:true: sync-end toggle:closed>open:");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#hide-all-popovers-until", "6.12.1")]
    public void Showing_an_auto_popover_hides_others_except_its_ancestors()
    {
        var runtime = BuildEnv("<div id=a popover><div id=a1 popover></div></div><div id=b popover></div><div id=m popover=manual></div>");
        Eval(runtime, """
            const $ = id => document.getElementById(id);
            const open = () => ['a', 'a1', 'b', 'm'].filter(id => $(id).matches(':popover-open')).join('+');
            const out = [];
            $('m').showPopover();
            $('a').showPopover();
            $('a1').showPopover();
            out.push(open());
            $('b').showPopover();
            out.push(open());
            $('a').showPopover();
            $('a1').showPopover();
            $('a').hidePopover();
            out.push(open());
            result = out.join('|');
        """).AsString.Should().Be("a+a1+m|b+m|m");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#popover-target-attribute-activation-behavior", "6.12.3")]
    public void Popover_target_buttons_toggle_show_and_hide()
    {
        var runtime = BuildEnv("""
            <div id=p popover></div>
            <button id=t popovertarget=p>t</button>
            <button id=s popovertarget=p popovertargetaction=show>s</button>
            <button id=h popovertarget=p popovertargetaction=hide>h</button>
            <form><button id=f popovertarget=p>f</button><button id=fb type=button popovertarget=p>fb</button></form>
            """);
        Eval(runtime, """
            const $ = id => document.getElementById(id);
            const p = $('p');
            var sources = [];
            p.addEventListener('beforetoggle', e => sources.push(e.source ? e.source.id : ''));
            const out = [$('t').popoverTargetElement === p, $('t').popoverTargetAction, $('s').popoverTargetAction];
            $('t').click(); out.push(p.matches(':popover-open'));
            $('s').click(); out.push(p.matches(':popover-open'));
            $('t').click(); out.push(p.matches(':popover-open'));
            $('h').click(); out.push(p.matches(':popover-open'));
            $('fb').click(); out.push(p.matches(':popover-open'));
            $('h').click();
            $('t').disabled = true;
            $('t').click(); out.push(p.matches(':popover-open'));
            result = out.join() + '|' + sources.join();
        """).AsString.Should().Be("true,toggle,show,true,true,false,false,true,false|t,,fb,");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#the-popover-attribute", "6.12")]
    public void Removing_the_attribute_or_the_element_hides_without_events()
    {
        var runtime = BuildEnv("<div id=p popover></div><div id=q popover=manual></div>");
        Eval(runtime, """
            const p = document.getElementById('p'), q = document.getElementById('q');
            var events = 0;
            for (const el of [p, q]) { el.addEventListener('beforetoggle', () => events++); }
            p.showPopover(); q.showPopover();
            events = 0;
            p.removeAttribute('popover');
            q.remove();
            const out = [p.matches(':popover-open'), q.matches(':popover-open'), events];
            document.body.append(q);
            out.push(q.matches(':popover-open'));
            p.popover = 'auto'; p.showPopover(); p.popover = 'manual';
            out.push(p.matches(':popover-open'));
            result = out.join();
        """).AsString.Should().Be("false,false,0,false,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#show-popover", "6.12.1")]
    public void Beforetoggle_handlers_that_show_each_other_are_bounded()
    {
        var runtime = BuildEnv("<div id=a popover></div><div id=b popover></div>");
        Eval(runtime, Err + """
            const a = document.getElementById('a'), b = document.getElementById('b');
            var calls = 0;
            a.addEventListener('beforetoggle', e => { calls++; if (e.newState === 'open') { b.showPopover(); a.showPopover(); } });
            b.addEventListener('beforetoggle', e => { calls++; if (e.newState === 'open') { a.showPopover(); b.showPopover(); } });
            const error = err(() => a.showPopover());
            const open = [a, b].filter(x => x.matches(':popover-open')).length;
            result = [error, open <= 2, calls < 10000].join();
        """).AsString.Should().Be("none,true,true");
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
