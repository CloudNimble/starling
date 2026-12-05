// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §4.13 customized built-in elements and move reactions: <c>define</c> with
/// <c>extends</c>, elements with an <c>is</c> value, and <c>moveBefore</c>.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#customized-built-in-element", "4.13.1")]
public sealed class CustomizedBuiltInTests
{
    private const string Err = "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n";

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-define", "4.13.4")]
    public void Define_with_extends_checks_the_extended_element()
    {
        var runtime = BuildEnv("");
        Eval(runtime, Err + """
            const log = [];
            const options = { get extends() { log.push('extends'); return 'div'; } };
            result = [
              err(() => customElements.define('x-q', () => {}, options)),
              log.join(),
              err(() => customElements.define('x-a', class extends HTMLElement {}, { extends: 'x-b' })),
              err(() => customElements.define('x-c', class extends HTMLElement {}, { extends: 'bogus' })),
              err(() => customElements.define('x-d', class extends HTMLElement {}, { extends: 'applet' })),
              err(() => customElements.define('x-e', class extends HTMLDivElement {}, { extends: 'div' })),
              customElements.getName(customElements.get('x-e')),
            ].join('|');
        """).AsString.Should().Be("TypeError|extends|NotSupportedError|NotSupportedError|NotSupportedError|none|x-e");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#html-element-constructors", "3.2.3")]
    public void Constructor_creates_the_extended_element_with_an_is_value()
    {
        var runtime = BuildEnv("");
        Eval(runtime, Err + """
            class B extends HTMLButtonElement {}
            customElements.define('x-b', B, { extends: 'button' });
            class Wrong extends HTMLElement {}
            customElements.define('x-w', Wrong, { extends: 'button' });
            class Auto extends HTMLButtonElement {}
            customElements.define('x-auto', Auto);
            const b = new B();
            result = [
              b.localName, b instanceof B, b instanceof HTMLButtonElement, b.matches(':defined'), b.outerHTML,
              err(() => new Wrong()), err(() => new Auto()), err(() => b.attachInternals()),
            ].join('|');
        """).AsString.Should().Be(
            "button|true|true|true|<button is=\"x-b\"></button>|TypeError|TypeError|NotSupportedError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#upgrades", "4.13.5")]
    public void Parsed_elements_with_an_is_attribute_upgrade_when_defined()
    {
        var runtime = BuildEnv("<button id=a is=x-b></button><div id=b is=x-b></div><x-b id=c></x-b>");
        Eval(runtime, """
            const $ = id => document.getElementById(id);
            const out = [$('a').matches(':defined'), $('b').matches(':defined'), $('c').matches(':defined')];
            const late = document.createElement('button');
            late.setAttribute('is', 'x-b');
            document.body.append(late);
            class B extends HTMLButtonElement { constructor() { super(); this.made = true; } }
            customElements.define('x-b', B, { extends: 'button' });
            out.push($('a') instanceof B, $('a').made, $('b') instanceof B, $('c') instanceof B, late instanceof B,
              $('a').matches(':defined'), $('b').matches(':defined'));
            const clone = $('a').cloneNode();
            clone.removeAttribute('is');
            clone.removeAttribute('id');
            out.push(clone instanceof B, clone.outerHTML);
            result = out.join();
        """).AsString.Should().Be("false,false,false,true,true,false,false,false,true,false,true,<button is=\"x-b\"></button>");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-document-createelement", "4.5")]
    public void CreateElement_takes_is_from_the_options_dictionary()
    {
        var runtime = BuildEnv("");
        Eval(runtime, """
            const out = [];
            const before = document.createElement('button', { is: 'x-b' });
            out.push(before.matches(':defined'), before.outerHTML);
            class B extends HTMLButtonElement { connectedCallback() { out.push('connected'); } }
            customElements.define('x-b', B, { extends: 'button' });
            out.push(before instanceof B);
            document.body.append(before);
            const now = document.createElement('button', { is: 'x-b' });
            const ns = document.createElementNS('http://www.w3.org/1999/xhtml', 'button', { is: 'x-b' });
            const legacy = document.createElement('button', 'x-b');
            const other = document.createElement('div', { is: 'x-b' });
            const unknown = document.createElement('foo', { is: 'x-b' });
            out.push(now instanceof B, ns instanceof B, legacy instanceof B, other instanceof B, other.matches(':defined'),
              unknown instanceof HTMLUnknownElement, other instanceof HTMLDivElement);
            result = out.join();
        """).AsString.Should().Be("false,<button is=\"x-b\"></button>,false,connected,true,true,false,false,false,true,true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-parentnode-movebefore", "4.2.6")]
    public void MoveBefore_runs_connectedMoveCallback_or_disconnect_and_connect()
    {
        var runtime = BuildEnv("<div id=a><x-m id=m><x-p id=p></x-p></x-m></div><div id=b></div>");
        Eval(runtime, Err + """
            const log = [];
            customElements.define('x-m', class extends HTMLElement {
              connectedCallback() { log.push('m:connected'); }
              disconnectedCallback() { log.push('m:disconnected'); }
              connectedMoveCallback() { log.push('m:move'); }
            });
            customElements.define('x-p', class extends HTMLElement {
              connectedCallback() { log.push('p:connected'); }
              disconnectedCallback() { log.push('p:disconnected'); }
            });
            log.length = 0;
            const $ = id => document.getElementById(id);
            $('b').moveBefore($('m'), null);
            const out = [log.join(' '), $('m').parentNode.id];
            const detached = document.createElement('div');
            out.push(err(() => detached.moveBefore($('m'), null)), err(() => $('m').moveBefore($('b'), null)),
              err(() => $('a').moveBefore($('m'), $('p'))), err(() => $('b').moveBefore(document.createComment('c').ownerDocument.doctype, null)));
            result = out.join('|');
        """).AsString.Should().Be(
            "m:move p:disconnected p:connected|b|HierarchyRequestError|HierarchyRequestError|NotFoundError|HierarchyRequestError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#custom-element-reactions", "4.13.6")]
    public void A_connectedMoveCallback_that_moves_itself_is_bounded()
    {
        var runtime = BuildEnv("<div id=a><x-r id=r></x-r></div><div id=b></div>");
        Eval(runtime, """
            var moves = 0;
            customElements.define('x-r', class extends HTMLElement {
              connectedMoveCallback() {
                moves++;
                try {
                  const target = this.parentNode.id === 'a' ? 'b' : 'a';
                  document.getElementById(target).moveBefore(this, null);
                } catch (e) { }
              }
            });
            document.getElementById('b').moveBefore(document.getElementById('r'), null);
            result = [moves > 1, document.getElementById('r').isConnected].join();
        """).AsString.Should().Be("true,true");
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
        runtime.DrainMicrotasks();
        return runtime.GetGlobal("result");
    }
}
