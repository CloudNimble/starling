// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §4.13 custom elements through script: the registry, the HTML
/// element constructor, upgrades and the lifecycle callbacks.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html", "4.13")]
public sealed class CustomElementsTests
{
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-define", "4.13.4")]
    public void Define_registers_a_class_that_extends_HTMLElement()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            class XA extends HTMLElement {}
            // Classes may extend any element interface object; only construction checks it.
            class XB extends HTMLDivElement {}
            class XC extends Element {}
            customElements.define('x-a', XA);
            result = [
              typeof customElements.define,
              customElements.get('x-a') === XA,
              customElements.get('x-b') === undefined,
              customElements.getName(XA),
              customElements.getName(XB),
              customElements instanceof CustomElementRegistry,
            ].join();
        """).AsString.Should().Be("function,true,true,x-a,,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-define", "4.13.4")]
    public void Define_throws_for_invalid_names_reused_names_and_constructors()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            class A extends HTMLElement {}
            customElements.define('a-a', A);
            result = [
              err(() => customElements.define('nohyphen', class extends HTMLElement {})),
              err(() => customElements.define('Up-per', class extends HTMLElement {})),
              err(() => customElements.define('1-a', class extends HTMLElement {})),
              err(() => customElements.define('font-face', class extends HTMLElement {})),
              err(() => customElements.define('b-b', () => {})),
              err(() => customElements.define('a-a', class extends HTMLElement {})),
              err(() => customElements.define('c-c', A)),
              err(() => customElements.define('d-d', class extends HTMLElement {}, { extends: 'x-y' })),
              err(() => customElements.define('math-\u03b1', class extends HTMLElement {})),
            ].join();
        """).AsString.Should().Be(
            "SyntaxError,SyntaxError,SyntaxError,SyntaxError,TypeError,NotSupportedError,NotSupportedError,NotSupportedError,none");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#html-element-constructors", "3.2.3")]
    public void HTMLElement_constructor_needs_a_definition_for_new_target()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            class Undefined extends HTMLElement {}
            class Div extends HTMLDivElement {}
            customElements.define('x-div', Div);
            class Made extends HTMLElement { constructor() { super(); this.made = true; } }
            customElements.define('x-made', Made);
            var m = new Made();
            result = [
              err(() => new HTMLElement()),
              err(() => HTMLElement()),
              err(() => new Undefined()),
              err(() => new Div()),
              m instanceof Made, m.made, m.localName, m.tagName, m.isConnected,
              document.createElement('x-made') instanceof Made,
            ].join();
        """).AsString.Should().Be("TypeError,TypeError,TypeError,TypeError,true,true,x-made,X-MADE,false,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#upgrades", "4.13.5")]
    public void Define_upgrades_parsed_elements_in_tree_order()
    {
        var runtime = BuildEnv("""
            <x-up id="one" a="1" b="2"><span></span></x-up><p><x-up id="two"></x-up></p>
            """);
        Eval(runtime, """
            var log = [];
            var first = document.getElementById('one');
            var before = [first instanceof HTMLElement, first.matches(':defined')].join();
            class Up extends HTMLElement {
              static observedAttributes = ['a'];
              constructor() { super(); log.push('ctor ' + this.id + ' children=' + this.children.length); }
              attributeChangedCallback(n, o, v, ns) { log.push('attr ' + this.id + ' ' + n + ' ' + o + ' ' + v + ' ' + ns); }
              connectedCallback() { log.push('connected ' + this.id); }
            }
            customElements.define('x-up', Up);
            log.push('defined');
            result = before + '|' + [first instanceof Up, first === document.getElementById('one'),
              first.matches(':defined')].join() + '|' + log.join(';');
        """).AsString.Should().Be(
            "true,false|true,true,true|ctor one children=1;attr one a null 1 null;connected one;ctor two children=0;connected two;defined");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#custom-element-reactions", "4.13.6")]
    public void Lifecycle_callbacks_run_when_the_dom_operation_returns()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            customElements.define('x-life', class extends HTMLElement {
              static get observedAttributes() { return ['watched']; }
              connectedCallback() { log.push('connected siblings=' + this.parentNode.children.length); }
              disconnectedCallback() { log.push('disconnected'); }
              adoptedCallback(o, n) { log.push('adopted ' + (o === document) + ' ' + (n === other)); }
              attributeChangedCallback(n, o, v) { log.push(n + ':' + o + '->' + v); }
            });
            var other = document.implementation.createHTMLDocument('');
            var host = document.createElement('div');
            document.body.appendChild(host);
            host.innerHTML = '<x-life></x-life><x-life></x-life>';
            log.push('after innerHTML');
            var el = host.firstChild;
            el.setAttribute('watched', 'v');
            el.setAttribute('ignored', 'v');
            log.push('after setAttribute');
            el.remove();
            log.push('after remove');
            other.adoptNode(el);
            log.push('after adoptNode');
            result = log.join(';');
        """).AsString.Should().Be(
            "connected siblings=2;connected siblings=2;after innerHTML;watched:null->v;after setAttribute;"
            + "disconnected;after remove;adopted true true;after adoptNode");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#concept-try-upgrade", "4.13.5")]
    public void Elements_upgrade_when_connected_cloned_or_upgraded_explicitly()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            class Late extends HTMLElement {}
            customElements.define('x-late', Late);
            var detached = document.createElement('div');
            detached.innerHTML = '<x-late></x-late>';
            var parsedDetached = detached.firstChild instanceof Late;
            var clone = detached.cloneNode(true).firstChild instanceof Late;
            customElements.upgrade(detached);
            var explicit = detached.firstChild instanceof Late;
            var other = document.createElement('div');
            other.innerHTML = '<x-late></x-late>';
            document.body.appendChild(other);
            result = [parsedDetached, clone, explicit, other.firstChild instanceof Late].join();
        """).AsString.Should().Be("false,true,true,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#upgrades", "4.13.5")]
    public void A_throwing_constructor_or_callback_is_reported_and_other_elements_continue()
    {
        var runtime = BuildEnv("<x-bad></x-bad><x-good></x-good>");
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(message);
            }
        };
        Eval(runtime, """
            var reported = [];
            window.onerror = function (message) { reported.push(message); };
            class Bad extends HTMLElement {
              #value = this.notAMethod();
            }
            class Good extends HTMLElement {
              connectedCallback() { throw new Error('connected failed'); }
            }
            customElements.define('x-bad', Bad);
            customElements.define('x-good', Good);
            var created = document.createElement('x-bad');
            var good = document.querySelector('x-good');
            document.body.appendChild(good);
            // super() already gave the element its prototype when the field initializer threw.
            result = [
              document.querySelector('x-bad') instanceof Bad,
              document.querySelector('x-bad').matches(':defined'),
              good instanceof Good,
              created instanceof HTMLUnknownElement, created.matches(':defined'),
              reported.length,
            ].join();
        """).AsString.Should().Be("true,false,true,true,false,4");
        errors.Should().HaveCount(4);
        errors.Should().Contain(e => e.Contains("connected failed", StringComparison.Ordinal));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-whendefined", "4.13.4")]
    public void WhenDefined_resolves_with_the_constructor_and_rejects_invalid_names()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            class W extends HTMLElement {}
            customElements.whenDefined('x-w').then(c => log.push('resolved ' + (c === W)));
            customElements.whenDefined('nope').catch(e => log.push('rejected ' + e.name));
            customElements.define('x-w', W);
            customElements.whenDefined('x-w').then(c => log.push('defined ' + (c === W)));
            result = log;
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = log.join(';');").AsString
            .Should().Be("rejected SyntaxError;resolved true;defined true");
    }

    // -- helpers ---------------------------------------------------------

    private static (JsRuntime, Document) BuildEnv()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return (runtime, doc);
    }

    // The parser builds the tree before script runs, as for a loaded page.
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
