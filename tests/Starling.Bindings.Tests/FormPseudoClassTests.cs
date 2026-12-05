// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The form pseudo-classes of HTML §4.16.3, read through
/// <c>Element.matches</c> from the constraint validation state.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/semantics-other.html#pseudo-classes", "4.16.3")]
public sealed class FormPseudoClassTests
{
    private const string Matching = """
        var names = [':valid', ':invalid', ':user-valid', ':user-invalid', ':in-range', ':out-of-range',
          ':required', ':optional', ':read-only', ':read-write', ':placeholder-shown', ':default', ':indeterminate'];
        function matching(id) {
          var e = document.getElementById(id);
          return id + '=' + names.filter(function (n) { return e.matches(n); }).join(' ');
        }

        """;

    [SpecFact]
    public void Built_in_controls_match_from_their_validity_and_mutability()
    {
        var runtime = BuildEnv("""
            <input id=empty required placeholder=p>
            <input id=filled required value=x placeholder=p>
            <input id=low type=number min=5 value=1>
            <input id=ok type=number min=5 max=9 value=7>
            <input id=plain type=number value=7>
            <input id=box type=checkbox checked>
            <input id=ro readonly value=x>
            <textarea id=ta maxlength=2></textarea>
            <select id=sel required><option value="">-</option></select>
            <div id=div required></div>
            <input id=hidden type=hidden required>
            """);

        Eval(runtime, Matching + """
            result = ['empty', 'filled', 'low', 'ok', 'plain', 'box', 'ro', 'ta', 'sel', 'div', 'hidden'].map(matching).join('|');
            """).AsString.Split('|').Should().Equal(
            "empty=:invalid :required :read-write :placeholder-shown",
            "filled=:valid :required :read-write",
            "low=:invalid :out-of-range :optional :read-write",
            "ok=:valid :in-range :optional :read-write",
            "plain=:valid :optional :read-write",
            "box=:valid :optional :read-only :default",
            "ro=:optional :read-only",
            "ta=:valid :optional :read-write",
            "sel=:invalid :required :read-only",
            "div=:read-only",
            "hidden=:read-only");
    }

    [SpecFact]
    public void Placeholder_shown_follows_the_current_value_not_the_value_attribute()
    {
        var runtime = BuildEnv("<input id=a placeholder=p value=x><textarea id=t placeholder=p>x</textarea>");

        Eval(runtime, """
            var a = document.getElementById('a');
            var t = document.getElementById('t');
            var seen = [a.matches(':placeholder-shown'), t.matches(':placeholder-shown')];
            a.value = '';
            t.value = '';
            seen.push(a.matches(':placeholder-shown'), t.matches(':placeholder-shown'));
            result = seen.join();
            """).AsString.Should().Be("false,false,true,true");
    }

    [SpecFact]
    public void A_form_and_a_fieldset_are_invalid_while_a_control_they_hold_is_invalid()
    {
        var runtime = BuildEnv("""
            <form id=f><fieldset id=fs><input id=i required></fieldset><fieldset id=other></fieldset></form>
            <form id=g></form><input id=outside form=g required>
            """);

        Eval(runtime, """
            function state(id) { var e = document.getElementById(id); return e.matches(':valid') ? 'valid' : e.matches(':invalid') ? 'invalid' : 'none'; }
            var seen = [state('f'), state('fs'), state('other'), state('g')];
            document.getElementById('i').value = 'x';
            document.getElementById('outside').value = 'x';
            seen.push(state('f'), state('fs'), state('g'));
            result = seen.join();
            """).AsString.Should().Be("invalid,invalid,valid,invalid,valid,valid,valid");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-elementinternals-setvalidity", "4.13.7.4")]
    public void A_form_associated_custom_element_matches_from_its_internals_validity()
    {
        var runtime = BuildEnv("<form id=f><x-v id=v></x-v></form>");

        Eval(runtime, """
            class V extends HTMLElement { static formAssociated = true; constructor() { super(); this.i = this.attachInternals(); } }
            customElements.define('x-v', V);
            var v = document.getElementById('v');
            var f = document.getElementById('f');
            var seen = [v.matches(':valid'), f.matches(':valid')];
            v.i.setValidity({ customError: true }, 'bad');
            seen.push(v.matches(':invalid'), f.matches(':invalid'));
            v.setAttribute('readonly', '');
            seen.push(v.matches(':invalid'), v.matches(':valid'), f.matches(':valid'));
            result = seen.join();
            """).AsString.Should().Be("true,true,true,true,false,false,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#user-validity", "4.10.18")]
    public void User_validity_starts_at_a_submission_attempt_and_ends_at_reset()
    {
        var runtime = BuildEnv("<form id=f><input id=a required><input id=b value=x required><button id=s>Go</button></form>");

        Eval(runtime, Matching + """
            var f = document.getElementById('f');
            var seen = [matching('a'), matching('b')];
            f.requestSubmit();
            seen.push(matching('a'), matching('b'));
            f.reset();
            seen.push(matching('a'));
            result = seen.join('|');
            """).AsString.Split('|').Should().Equal(
            "a=:invalid :required :read-write",
            "b=:valid :required :read-write",
            "a=:invalid :user-invalid :required :read-write",
            "b=:valid :user-valid :required :read-write",
            "a=:invalid :required :read-write");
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
