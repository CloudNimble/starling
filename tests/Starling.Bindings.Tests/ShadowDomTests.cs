// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>DOM §4.8 and §4.9 shadow roots through script: <c>attachShadow</c>,
/// the <c>ShadowRoot</c> interface, and custom element reactions that cross a
/// shadow boundary.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#interface-shadowroot", "4.8")]
public sealed class ShadowDomTests
{
    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-element-attachshadow", "4.9")]
    public void AttachShadow_returns_a_shadow_root_for_valid_host_names()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var names = ['article', 'aside', 'blockquote', 'body', 'div', 'footer', 'h1', 'h2', 'h3', 'h4', 'h5',
              'h6', 'header', 'main', 'nav', 'p', 'section', 'span', 'x-custom', 'my-element-2'];
            result = names.map(function (name) {
              var root = document.createElement(name).attachShadow({ mode: 'open' });
              return root instanceof ShadowRoot && root instanceof DocumentFragment && root.nodeType === 11;
            }).join();
        """).AsString.Should().Be(string.Join(',', Enumerable.Repeat("true", 20)));
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-attach-a-shadow-root", "4.9")]
    public void AttachShadow_throws_for_an_invalid_host_a_second_attach_and_a_bad_init()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var twice = document.createElement('div');
            twice.attachShadow({ mode: 'open' });
            var closedTwice = document.createElement('div');
            closedTwice.attachShadow({ mode: 'closed' });
            result = [
              err(() => document.createElement('a').attachShadow({ mode: 'open' })),
              err(() => document.createElement('img').attachShadow({ mode: 'open' })),
              err(() => document.createElement('input').attachShadow({ mode: 'open' })),
              err(() => document.createElement('nohyphen').attachShadow({ mode: 'open' })),
              err(() => document.createElementNS('http://www.w3.org/2000/svg', 'div').attachShadow({ mode: 'open' })),
              err(() => twice.attachShadow({ mode: 'open' })),
              err(() => closedTwice.attachShadow({ mode: 'closed' })),
              err(() => document.createElement('div').attachShadow()),
              err(() => document.createElement('div').attachShadow({})),
              err(() => document.createElement('div').attachShadow({ mode: 'other' })),
              err(() => document.createElement('div').attachShadow({ mode: 'open', slotAssignment: 'auto' })),
            ].join();
        """).AsString.Should().Be(
            "NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,"
            + "NotSupportedError,NotSupportedError,TypeError,TypeError,TypeError,TypeError");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-element-shadowroot", "4.9")]
    public void ShadowRoot_getter_returns_an_open_root_and_hides_a_closed_one()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var open = document.createElement('div');
            var openRoot = open.attachShadow({ mode: 'open' });
            var closedHost = document.createElement('div');
            var closedRoot = closedHost.attachShadow({ mode: 'closed' });
            result = [
              document.createElement('div').shadowRoot,
              open.shadowRoot === openRoot,
              closedHost.shadowRoot,
              closedRoot instanceof ShadowRoot,
              closedRoot.host === closedHost,
            ].join();
        """).AsString.Should().Be(",true,,true,true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-shadowroot", "4.8")]
    public void ShadowRoot_reports_its_host_and_the_init_values()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var plain = document.createElement('div');
            var a = plain.attachShadow({ mode: 'open' });
            var full = document.createElement('section');
            var b = full.attachShadow({ mode: 'closed', delegatesFocus: true, slotAssignment: 'manual',
              clonable: true, serializable: true });
            result = [
              a.host === plain, a.mode, a.delegatesFocus, a.slotAssignment, a.clonable, a.serializable,
              b.host === full, b.mode, b.delegatesFocus, b.slotAssignment, b.clonable, b.serializable,
              a.parentNode, a.nodeName, a.ownerDocument === document,
              Object.getPrototypeOf(a) === ShadowRoot.prototype,
            ].join();
        """).AsString.Should().Be(
            "true,open,false,named,false,false,true,closed,true,manual,true,true,,#document-fragment,true,true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-documentfragment", "4.7")]
    public void ShadowRoot_inherits_the_fragment_members_and_stays_out_of_light_dom_queries()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var host = document.createElement('div');
            host.innerHTML = '<i id="light">light</i>';
            document.body.appendChild(host);
            var root = host.attachShadow({ mode: 'open' });
            var p = document.createElement('p');
            p.id = 'inner';
            p.className = 'c';
            root.append(p, 'text');
            var appended = [root.childNodes.length, root.firstElementChild === p, root.childElementCount,
              root.querySelector('.c') === p, root.querySelectorAll('p').length, root.getElementById('inner') === p,
              root.textContent].join();
            root.textContent = 'hi';
            result = appended + '|' + [
              root.textContent, root.firstChild.nodeType, root.firstElementChild,
              host.childNodes.length, host.firstChild.id, host.textContent, host.innerHTML,
              document.getElementById('inner'), document.querySelector('.c'), host.querySelector('p'),
              host.contains(root.firstChild), root.contains(root.firstChild),
            ].join();
        """).AsString.Should().Be(
            "2,true,1,true,1,true,text|hi,3,,1,light,light,<i id=\"light\">light</i>,,,,false,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-shadowroot-innerhtml", "8.5.4")]
    public void ShadowRoot_innerHTML_parses_with_the_host_as_context_and_serializes_the_children()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var host = document.createElement('div');
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<style>b { color: red }</style><b>bold</b><slot name="s"></slot>';
            var first = [root.childNodes.length, root.firstChild.localName, root.querySelector('b').textContent,
              root.querySelector('slot').name].join();
            root.innerHTML = '<p>replaced</p>';
            result = first + '|' + [root.childNodes.length, root.innerHTML, host.innerHTML === ''].join();
        """).AsString.Should().Be("3,style,bold,s|1,<p>replaced</p>,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#cereactions", "4.13.6")]
    public void ShadowRoot_innerHTML_runs_custom_element_reactions_before_it_returns()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            class Inner extends HTMLElement {
              constructor() { super(); log.push('ctor'); }
              connectedCallback() { log.push('connected'); }
              disconnectedCallback() { log.push('disconnected'); }
            }
            customElements.define('x-inner', Inner);
            var host = document.createElement('div');
            document.body.appendChild(host);
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<x-inner></x-inner>';
            log.push('set');
            root.innerHTML = '';
            log.push('cleared');
            result = log.join();
        """).AsString.Should().Be("ctor,connected,set,disconnected,cleared");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-getrootnode", "4.4")]
    public void GetRootNode_stops_at_the_shadow_root_unless_composed()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var host = document.createElement('div');
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<p><span></span></p>';
            var span = root.querySelector('span');
            var detached = [span.getRootNode() === root, span.getRootNode({ composed: true }) === host,
              root.getRootNode() === root, span.isConnected, root.isConnected].join();
            document.body.appendChild(host);
            result = detached + '|' + [span.getRootNode() === root, span.getRootNode({ composed: false }) === root,
              span.getRootNode({ composed: true }) === document, root.getRootNode({ composed: true }) === document,
              span.getRootNode().host === host, span.isConnected, root.isConnected].join();
        """).AsString.Should().Be("true,true,true,false,false|true,true,true,true,true,true,true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-eventtarget", "2.7")]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-mutationobserver", "4.3.1")]
    public void ShadowRoot_takes_listeners_and_is_a_mutation_observer_target()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var host = document.createElement('div');
            document.body.appendChild(host);
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<button></button>';
            var heard = [];
            root.addEventListener('ping', function (e) { heard.push(e.type + ' ' + e.target.localName); });
            root.querySelector('button').dispatchEvent(new Event('ping', { bubbles: true }));
            var records = [];
            var outside = [];
            new MutationObserver(function (list) {
              list.forEach(function (r) { records.push(r.type + ' ' + r.target.nodeName + ' ' + r.addedNodes.length); });
            }).observe(root, { childList: true, subtree: true });
            new MutationObserver(function (list) { outside.push(list.length); })
              .observe(document.body, { childList: true, subtree: true });
            root.appendChild(document.createElement('i'));
            root.querySelector('button').appendChild(document.createElement('b'));
            result = '';
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = heard.join() + '|' + records.join() + '|' + outside.length;").AsString
            .Should().Be("ping button|childList #document-fragment 1,childList BUTTON 1|0");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-clonenode", "4.4")]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-document-adoptnode", "4.5")]
    public void CloneNode_and_adoptNode_on_a_shadow_root_throw()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var host = document.createElement('div');
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<p></p>';
            var other = document.implementation.createHTMLDocument('');
            var copy = host.cloneNode(true);
            result = [
              err(() => root.cloneNode()),
              err(() => root.cloneNode(true)),
              err(() => other.adoptNode(root)),
              root.ownerDocument === document,
              copy.shadowRoot,
              root.firstChild.cloneNode(true).localName,
            ].join();
        """).AsString.Should().Be("NotSupportedError,NotSupportedError,HierarchyRequestError,true,,p");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-adopt", "4.5")]
    public void AdoptNode_moves_a_shadow_tree_with_its_host()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            class Inner extends HTMLElement {
              adoptedCallback(oldDocument, newDocument) {
                log.push('adopted ' + (oldDocument === document) + ' ' + (newDocument === other));
              }
            }
            customElements.define('x-inner', Inner);
            var other = document.implementation.createHTMLDocument('');
            var host = document.createElement('div');
            var root = host.attachShadow({ mode: 'open' });
            // Elements upgrade when they are connected.
            document.body.appendChild(host);
            root.innerHTML = '<x-inner><span>text</span></x-inner>';
            other.adoptNode(host);
            result = [host.ownerDocument === other, root.ownerDocument === other,
              root.firstChild.ownerDocument === other, root.querySelector('span').ownerDocument === other,
              root.querySelector('span').firstChild.ownerDocument === other, log.join()].join();
        """).AsString.Should().Be("true,true,true,true,true,adopted true true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "4.2.3")]
    public void A_host_cannot_be_inserted_into_its_own_shadow_tree()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var outer = document.createElement('section');
            var host = document.createElement('div');
            outer.appendChild(host);
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<p></p>';
            result = [
              err(() => root.appendChild(host)),
              err(() => root.firstChild.appendChild(outer)),
              err(() => root.firstChild.append(host)),
              err(() => root.replaceChild(outer, root.firstChild)),
              host.parentNode === outer,
            ].join();
        """).AsString.Should().Be(
            "HierarchyRequestError,HierarchyRequestError,HierarchyRequestError,HierarchyRequestError,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#custom-element-conformance", "4.13.2")]
    public void A_custom_element_attaches_a_shadow_root_from_its_constructor_a_field_or_connectedCallback()
    {
        var runtime = BuildEnv("<x-ctor></x-ctor><x-field></x-field><x-connected></x-connected>");
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(message);
            }
        };
        Eval(runtime, """
            class Ctor extends HTMLElement {
              constructor() { super(); this.root = this.attachShadow({ mode: 'open' }); this.root.textContent = 'c'; }
            }
            class Field extends HTMLElement {
              #root = this.attachShadow({ mode: 'closed' });
              get closedRoot() { return this.#root; }
            }
            class Connected extends HTMLElement {
              connectedCallback() { this.attachShadow({ mode: 'open' }).innerHTML = '<b>late</b>'; }
            }
            customElements.define('x-ctor', Ctor);
            customElements.define('x-field', Field);
            customElements.define('x-connected', Connected);
            var parsed = [document.querySelector('x-ctor'), document.querySelector('x-field'),
              document.querySelector('x-connected')];
            var created = document.createElement('x-ctor');
            var made = new Field();
            result = [
              parsed[0] instanceof Ctor, parsed[0].shadowRoot === parsed[0].root, parsed[0].shadowRoot.textContent,
              parsed[1] instanceof Field, parsed[1].shadowRoot, parsed[1].closedRoot instanceof ShadowRoot,
              parsed[1].closedRoot.mode, parsed[1].matches(':defined'),
              parsed[2].shadowRoot.firstChild.textContent,
              created instanceof Ctor, created.shadowRoot.host === created, created.childNodes.length,
              made.closedRoot.host === made,
            ].join();
        """).AsString.Should().Be("true,true,c,true,,true,closed,true,late,true,true,0,true");
        errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "4.2.3")]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-remove", "4.2.3")]
    public void Custom_elements_in_a_shadow_tree_connect_and_disconnect_with_their_host()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            class Inner extends HTMLElement {
              constructor() { super(); log.push('ctor ' + this.id); }
              connectedCallback() { log.push('connected ' + this.id + ' ' + this.isConnected); }
              disconnectedCallback() { log.push('disconnected ' + this.id + ' ' + this.isConnected); }
            }
            class Outer extends HTMLElement {
              constructor() {
                super();
                this.attachShadow({ mode: 'open' }).innerHTML =
                  '<x-inner id="one"></x-inner><div><x-inner id="two"></x-inner></div>';
              }
              connectedCallback() { log.push('connected outer'); }
              disconnectedCallback() { log.push('disconnected outer'); }
            }
            customElements.define('x-inner', Inner);
            customElements.define('x-outer', Outer);
            var outer = document.createElement('x-outer');
            outer.innerHTML = '<x-inner id="light"></x-inner>';
            log.push('created');
            var wrapper = document.createElement('section');
            wrapper.appendChild(outer);
            log.push('wrapped');
            document.body.appendChild(wrapper);
            log.push('inserted');
            wrapper.remove();
            log.push('removed');
            document.body.appendChild(wrapper);
            result = log.join(';');
        """).AsString.Should().Be(
            // The first insertion upgrades the inner elements; each is connected by then.
            "created;wrapped;"
            + "connected outer;ctor one;connected one true;ctor two;connected two true;ctor light;connected light true;"
            + "inserted;"
            + "disconnected outer;disconnected one false;disconnected two false;disconnected light false;removed;"
            + "connected outer;connected one true;connected two true;connected light true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#upgrades", "4.13.5")]
    public void An_upgraded_host_builds_a_shadow_tree_whose_custom_elements_react_inside_its_constructor()
    {
        var runtime = BuildEnv("<x-outer></x-outer>");
        Eval(runtime, """
            var log = [];
            class Inner extends HTMLElement {
              constructor() { super(); log.push('ctor inner'); }
              connectedCallback() { log.push('connected inner'); }
            }
            class Outer extends HTMLElement {
              constructor() {
                super();
                log.push('ctor outer start');
                this.attachShadow({ mode: 'open' }).innerHTML = '<x-inner></x-inner>';
                log.push('ctor outer end');
              }
              connectedCallback() { log.push('connected outer'); }
            }
            customElements.define('x-inner', Inner);
            customElements.define('x-outer', Outer);
            result = log.join(';') + '|' + (document.querySelector('x-outer').shadowRoot.firstChild instanceof Inner);
        """).AsString.Should().Be(
            "ctor outer start;ctor inner;connected inner;ctor outer end;connected outer|true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-define", "4.13.4")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-upgrade", "4.13.4")]
    public void Define_and_upgrade_reach_elements_inside_shadow_trees()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var log = [];
            var host = document.createElement('div');
            document.body.appendChild(host);
            var root = host.attachShadow({ mode: 'closed' });
            root.innerHTML = '<x-late id="a"></x-late><p><x-late id="b"></x-late></p>';
            var nested = root.querySelector('p').attachShadow({ mode: 'open' });
            nested.innerHTML = '<x-late id="c"></x-late>';
            var before = root.firstChild.matches(':defined');
            class Late extends HTMLElement {
              constructor() { super(); log.push('ctor ' + this.id); }
              connectedCallback() { log.push('connected ' + this.id); }
            }
            customElements.define('x-late', Late);
            log.push('defined');

            var detached = document.createElement('div');
            detached.attachShadow({ mode: 'open' }).innerHTML = '<x-late id="d"></x-late>';
            var inner = detached.shadowRoot.firstChild;
            var beforeUpgrade = inner instanceof Late;
            customElements.upgrade(detached);
            result = [before, root.firstChild.matches(':defined'), root.firstChild instanceof Late,
              beforeUpgrade, inner instanceof Late].join() + '|' + log.join(';');
        """).AsString.Should().Be(
            "false,true,true,false,true|ctor a;connected a;ctor c;connected c;ctor b;connected b;defined;ctor d");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-element-attachshadow", "4.9")]
    public void A_script_wrapper_around_attachShadow_keeps_working()
    {
        // GitHub's invoker polyfill replaces the method on the prototype and
        // calls the saved one for every new root.
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var roots = [];
            var saved = HTMLElement.prototype.attachShadow;
            HTMLElement.prototype.attachShadow = function (init) {
              var root = saved.call(this, init);
              roots.push(root);
              return root;
            };
            class Time extends HTMLElement {
              constructor() {
                super();
                this.root = this.shadowRoot ? this.shadowRoot : this.attachShadow ? this.attachShadow({ mode: 'open' }) : this;
              }
            }
            customElements.define('x-time', Time);
            var element = document.createElement('x-time');
            result = [typeof saved, saved === Element.prototype.attachShadow, element instanceof Time,
              element.root === element.shadowRoot, roots.length, roots[0] === element.root].join();
        """).AsString.Should().Be("function,true,true,true,1,true");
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
