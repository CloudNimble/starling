// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary><c>focus()</c> and <c>blur()</c> run the focusing and unfocusing steps.</summary>
[TestClass]
public sealed class ScriptFocusTests
{
    private const string Log = """
        var log = [];
        ['focus', 'blur', 'focusin', 'focusout', 'change'].forEach(function (type) {
          document.addEventListener(type, function (e) {
            log.push(type + ':' + (e.relatedTarget ? e.relatedTarget.id : 'null') + '/' + e.bubbles + '/' + e.composed
              + '/' + e.isTrusted + '/' + (document.activeElement ? document.activeElement.id || document.activeElement.localName : 'null')
              + '@' + e.target.id);
          }, true);
        });

        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-update-steps", "6.6.4")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-focus", "6.6.5")]
    public void Focus_and_blur_fire_focus_events_with_related_targets()
    {
        var runtime = BuildEnv("<input id=a><input id=b><div id=plain></div>");

        Eval(runtime, Log + """
            var a = document.getElementById('a');
            var b = document.getElementById('b');
            a.focus();
            a.focus();
            document.getElementById('plain').focus();
            var detached = document.createElement('input');
            detached.id = 'detached';
            detached.focus();
            b.focus();
            a.blur();
            b.blur();
            result = log.join(' ') + ' | ' + document.activeElement.localName;
            """).AsString.Should().Be(string.Join(' ',
            "focus:null/false/true/true/a@a focusin:null/true/true/true/a@a",
            "blur:b/false/true/true/body@a focusout:b/true/true/true/body@a focus:a/false/true/true/b@b focusin:a/true/true/true/b@b",
            "blur:null/false/true/true/body@b focusout:null/true/true/true/body@b | body"));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-update-steps", "6.6.4")]
    public void A_blur_listener_that_moves_focus_wins_over_the_original_focus()
    {
        var runtime = BuildEnv("<input id=a><input id=b><input id=c>");

        Eval(runtime, """
            var a = document.getElementById('a');
            a.focus();
            a.addEventListener('blur', function () { document.getElementById('c').focus(); }, { once: true });
            document.getElementById('b').focus();
            result = document.activeElement.id;
            """).AsString.Should().Be("c");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-document-hasfocus", "6.6.5")]
    public void Document_has_focus_while_the_page_is_shown()
    {
        var runtime = BuildEnv("<input id=a>");

        Eval(runtime, "result = String(document.hasFocus());").AsString.Should().Be("true");
    }

    [SpecFact]
    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#the-focus-pseudo", "9.2")]
    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#the-focus-within-pseudo", "9.4")]
    public void Selector_queries_see_script_focus()
    {
        var runtime = BuildEnv("<div id=box><button id=a>a</button></div>");

        Eval(runtime, """
            document.getElementById('a').focus();
            result = [document.querySelector(':focus').id, document.querySelector('div:focus-within').id,
              document.getElementById('a').matches(':focus-visible')].join();
            """).AsString.Should().Be("a,box,true");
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
