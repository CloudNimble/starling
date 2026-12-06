using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Bindings.Tests;

/// <summary>
/// B5-1 tests for the Window / document / EventTarget JS bindings.
/// </summary>
[TestClass]
public sealed class WindowDocumentTests
{
    [TestMethod]
    public void Window_equals_global_this()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = (window === globalThis) && (self === window);")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Document_is_stable_identity()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = window.document === document && document === document;")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Document_create_element_tag_name_is_uppercase()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = document.createElement('div').tagName;")
            .AsString.Should().Be("DIV");
    }

    [TestMethod]
    public void Html_element_specific_instanceof_checks_use_tag_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var input = document.createElement('input');
            var button = document.createElement('button');
            var option = document.createElement('option');
            var select = document.createElement('select');
            var textarea = document.createElement('textarea');
            var span = document.createElement('span');
            result =
                input instanceof HTMLElement &&
                input instanceof HTMLInputElement &&
                button instanceof HTMLButtonElement &&
                option instanceof HTMLOptionElement &&
                select instanceof HTMLSelectElement &&
                textarea instanceof HTMLTextAreaElement &&
                !(span instanceof HTMLInputElement) &&
                !(span instanceof HTMLButtonElement);
        """).AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Window_listener_gets_the_window_as_this_and_as_the_event_targets()
    {
        // DOM §2.7 inner invoke: the callback this value is the current target.
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var seen = [];
            window.addEventListener('ping', function (e) {
                seen.push(this === window, e.currentTarget === window, e.target === window);
            });
            window.dispatchEvent(new Event('ping'));
            result = seen.join();
        """).AsString.Should().Be("true,true,true");
    }

    [TestMethod]
    public void Element_id_attribute_round_trips()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "var e = document.createElement('div'); e.setAttribute('id', 'foo'); result = e.getAttribute('id');")
            .AsString.Should().Be("foo");
        Eval(runtime, "var e = document.createElement('div'); e.setAttribute('id', 'foo'); result = e.id;")
            .AsString.Should().Be("foo");
        Eval(runtime, "var e = document.createElement('div'); e.id = 'bar'; result = e.getAttribute('id');")
            .AsString.Should().Be("bar");
    }

    [TestMethod]
    public void Document_body_append_child_makes_node_part_of_children()
    {
        var (runtime, doc) = BuildEnv();
        Eval(runtime, """
            var e = document.createElement('span');
            e.id = 'hello';
            document.body.appendChild(e);
            result = document.body.children.length;
        """).AsNumber.Should().Be(1);
        doc.GetElementById("hello").Should().NotBeNull();
        // children is a live HTMLCollection (DOM §4.2.10), not a JS Array.
        Eval(runtime, "result = Object.prototype.toString.call(document.body.children);")
            .AsString.Should().Be("[object HTMLCollection]");
    }

    [TestMethod]
    public void Add_event_listener_fires_with_this_equal_to_target()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (lvl, msg) => errors.Add($"{lvl} {msg}");
        Eval(runtime, """
            var btn = document.createElement('button');
            document.body.appendChild(btn);
            var fired = 0;
            var ttb = false; var ctb = false; var tgt = false;
            btn.addEventListener('click', function (e) {
                fired = fired + 1;
                ttb = (this === btn);
                ctb = (e.currentTarget === btn);
                tgt = (e.target === btn);
            });
            btn.dispatchEvent(new Event('click'));
        """);
        errors.Should().BeEmpty();
        runtime.GetGlobal("fired").AsNumber.Should().Be(1);
        runtime.GetGlobal("ttb").AsBool.Should().BeTrue("this should equal btn");
        runtime.GetGlobal("ctb").AsBool.Should().BeTrue("e.currentTarget should equal btn");
        runtime.GetGlobal("tgt").AsBool.Should().BeTrue("e.target should equal btn");
    }

    [TestMethod]
    public void Remove_event_listener_actually_unregisters()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var btn = document.createElement('button');
            document.body.appendChild(btn);
            var count = 0;
            var handler = function () { count = count + 1; };
            btn.addEventListener('click', handler);
            btn.removeEventListener('click', handler);
            btn.dispatchEvent(new Event('click'));
            result = count;
        """).AsNumber.Should().Be(0);
    }

    [TestMethod]
    public void Once_option_fires_only_once()
    {
        var (runtime, _) = BuildEnv();
        // `count` is a global (no enclosing block scope captured here).
        Eval(runtime, """
            count = 0;
            var btn = document.createElement('button');
            document.body.appendChild(btn);
            btn.addEventListener('x', function () { count = count + 1; }, { once: true });
            btn.dispatchEvent(new Event('x'));
            btn.dispatchEvent(new Event('x'));
        """);
        runtime.GetGlobal("count").AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Event_object_exposes_spec_fields()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            captured_type = '';
            captured_defaultPrevented = false;
            var btn = document.createElement('button');
            document.body.appendChild(btn);
            btn.addEventListener('boom', function (e) {
                e.preventDefault();
                captured_type = e.type;
                captured_defaultPrevented = e.defaultPrevented;
            });
            var ev = new Event('boom', { cancelable: true });
            btn.dispatchEvent(ev);
        """);
        runtime.GetGlobal("captured_type").AsString.Should().Be("boom");
        runtime.GetGlobal("captured_defaultPrevented").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Stop_propagation_halts_bubble()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var outer = document.createElement('div');
            var inner = document.createElement('span');
            outer.appendChild(inner);
            document.body.appendChild(outer);
            var outerCount = 0;
            outer.addEventListener('bubble', function () { outerCount = outerCount + 1; });
            inner.addEventListener('bubble', function (e) { e.stopPropagation(); });
            inner.dispatchEvent(new Event('bubble', { bubbles: true }));
            result = outerCount;
        """).AsNumber.Should().Be(0);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-document", "4.5 get the parent")]
    public void Event_composedPath_runs_from_the_target_through_the_document_to_the_window_except_for_load()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (lvl, msg) => errors.Add($"{lvl} {msg}");
        Eval(runtime, """
            var outer = document.createElement('div');
            var button = document.createElement('button');
            outer.appendChild(button);
            document.body.appendChild(outer);
            var seen = [];
            window.addEventListener('click', function (e) {
                var path = e.composedPath();
                seen.push([path[0] === button, path[1] === outer, path[path.length - 2] === document,
                    path[path.length - 1] === window, e.currentTarget === window, e.target === button].join());
            });
            window.addEventListener('load', function () { seen.push('load'); });
            button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
            document.dispatchEvent(new Event('load'));
            result = seen.join('|');
        """).AsString.Should().Be("true,true,true,true,true,true");
        errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-event-composedpath", "2.2")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/nav-history-apis.html#dom-window-event", "7.2.2")]
    public void ComposedPath_and_window_event_hide_a_closed_shadow_tree_from_script_outside_it()
    {
        using var page = new SessionPage();
        page.Run("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'closed' });
            var inner = root.appendChild(document.createElement('span'));
            var seen = [];
            inner.addEventListener('ping', function (e) {
                seen.push('inner:' + e.composedPath().length + ':' + (e.target === inner) + ':' + (window.event === undefined));
            });
            host.addEventListener('ping', function (e) {
                var path = e.composedPath();
                seen.push('host:' + path.length + ':' + (path[0] === host) + ':' + (e.target === host) + ':' + (window.event === e));
            });
            var ping = new Event('ping', { bubbles: true, composed: true });
            inner.dispatchEvent(ping);
            seen.push('after:' + (ping.target === host) + ':' + ping.composedPath().length);
            log(seen.join(' '));
            """);
        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("inner:7:true:true host:5:true:true:true after:true:0");
    }

    [TestMethod]
    public void MouseEvent_dispatch_preserves_subtype_accessors_for_listeners()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (lvl, msg) => errors.Add($"{lvl} {msg}");
        Eval(runtime, """
            var button = document.createElement('button');
            document.body.appendChild(button);
            var ok = false;
            button.addEventListener('click', function (e) {
                ok = e instanceof MouseEvent &&
                    e.clientX === 17 &&
                    e.clientY === 9 &&
                    e.button === 1;
            });
            button.dispatchEvent(new MouseEvent('click', {
                clientX: 17,
                clientY: 9,
                button: 1
            }));
            result = ok;
        """).AsBool.Should().BeTrue();
        errors.Should().BeEmpty();
    }

    [TestMethod]
    public void Window_location_href_reflects_install_url()
    {
        var (runtime, _) = BuildEnv("https://example.com/path?q=1#frag");
        Eval(runtime, "result = window.location.href;")
            .AsString.Should().Be("https://example.com/path?q=1#frag");
        Eval(runtime, "result = window.location.protocol;")
            .AsString.Should().Be("https:");
        Eval(runtime, "result = window.location.pathname;")
            .AsString.Should().Be("/path");
        Eval(runtime, "result = window.location.search;")
            .AsString.Should().Be("?q=1");
        Eval(runtime, "result = window.location.hash;")
            .AsString.Should().Be("#frag");
    }

    [TestMethod]
    public void Node_base_uri_reflects_document_url()
    {
        var (runtime, _) = BuildEnv("https://example.com/app/index.html");
        Eval(runtime, "result = document.baseURI;")
            .AsString.Should().Be("https://example.com/app/index.html");
        Eval(runtime, "result = document.body.baseURI;")
            .AsString.Should().Be("https://example.com/app/index.html");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#frozen-base-url", "4.2.3 frozen base URL: parse href relative to the document URL")]
    public void Node_base_uri_honors_first_base_href()
    {
        var (runtime, _) = BuildEnv("https://example.com/app/index.html");
        Eval(runtime, """
            var base = document.createElement('base');
            base.setAttribute('href', './assets/');
            document.body.appendChild(base);
            result = document.baseURI;
            """).AsString.Should().Be("https://example.com/app/assets/");
        Eval(runtime, """
            base.setAttribute('href', '/static/');
            result = document.baseURI;
            """).AsString.Should().Be("https://example.com/static/");
    }

    [TestMethod]
    public void Document_get_element_by_id_returns_wrapper()
    {
        var (runtime, doc) = BuildEnv();
        var target = doc.CreateElement("div");
        target.SetAttribute("id", "needle");
        doc.Body!.AppendChild(target);
        Eval(runtime, "result = document.getElementById('needle').tagName;")
            .AsString.Should().Be("DIV");
        Eval(runtime, "result = document.getElementById('missing');")
            .IsNull.Should().BeTrue();
    }

    [TestMethod]
    public void Wrapper_identity_is_stable_via_caching()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var a = document.body;
            var b = document.body;
            result = a === b;
        """).AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Document_prototype_is_exposed_via_constructor()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = Object.getPrototypeOf(document) === HTMLDocument.prototype && document instanceof Document;")
            .AsBool.Should().BeTrue();
        // body carries its real interface prototype (HTMLBodyElement.prototype),
        // which still chains through Element.prototype.
        Eval(runtime, "result = Object.getPrototypeOf(document.body) === HTMLBodyElement.prototype;")
            .AsBool.Should().BeTrue();
        Eval(runtime, "result = document.body instanceof Element;")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Window_add_event_listener_fires_on_window_dispatch()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            fired = 0;
            window.addEventListener('hello', function () { fired = fired + 1; });
            window.dispatchEvent(new Event('hello'));
        """);
        runtime.GetGlobal("fired").AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Unqualified_event_target_calls_act_on_the_window()
    {
        // Web IDL: an operation called with a null or undefined this value uses the global object.
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            fired = 0;
            function count() { fired = fired + 1; }
            addEventListener('hello', count);
            dispatchEvent(new Event('hello'));
            removeEventListener('hello', count);
            window.dispatchEvent(new Event('hello'));
        """);
        runtime.GetGlobal("fired").AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Text_content_round_trips_through_js()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var p = document.createElement('p');
            p.textContent = 'hello world';
            document.body.appendChild(p);
            result = p.textContent;
        """).AsString.Should().Be("hello world");
    }

    [TestMethod]
    public void Class_name_setter_writes_class_attribute()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var e = document.createElement('div');
            e.className = 'one two';
            result = e.getAttribute('class');
        """).AsString.Should().Be("one two");
    }

    [TestMethod]
    public void Query_selector_supports_id_class_and_tag()
    {
        var (runtime, doc) = BuildEnv();
        var p = doc.CreateElement("p");
        p.SetAttribute("id", "intro");
        p.SetAttribute("class", "lead");
        doc.Body!.AppendChild(p);

        Eval(runtime, "result = document.querySelector('#intro').tagName;")
            .AsString.Should().Be("P");
        Eval(runtime, "result = document.querySelector('.lead').tagName;")
            .AsString.Should().Be("P");
        Eval(runtime, "result = document.querySelector('p').tagName;")
            .AsString.Should().Be("P");
        Eval(runtime, "result = document.querySelectorAll('p').length;")
            .AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Query_selector_supports_compound_combinator_and_attribute_selectors()
    {
        var (runtime, doc) = BuildEnv();
        BuildCard(doc);

        // Compound + child combinator.
        Eval(runtime, "result = document.querySelector('div.card > span.title').tagName;")
            .AsString.Should().Be("SPAN");
        // Descendant combinator.
        Eval(runtime, "result = document.querySelector('.card span').className;")
            .AsString.Should().Be("title");
        // Attribute presence + value.
        Eval(runtime, "result = document.querySelector('[data-x]').tagName;")
            .AsString.Should().Be("P");
        Eval(runtime, "result = document.querySelector('[data-role=\"panel\"]').tagName;")
            .AsString.Should().Be("DIV");
        // :nth-child (span is child 1, p is child 2).
        Eval(runtime, "result = document.querySelector('.card p:nth-child(2)').tagName;")
            .AsString.Should().Be("P");
        // Selector list, in tree order.
        Eval(runtime, "result = document.querySelectorAll('div.card span, div.card p').length;")
            .AsNumber.Should().Be(2);
    }

    [TestMethod]
    public void Element_matches_and_closest_use_full_selector_grammar()
    {
        var (runtime, doc) = BuildEnv();
        BuildCard(doc);

        Eval(runtime, "result = document.querySelector('span').matches('.title');")
            .AsBool.Should().BeTrue();
        Eval(runtime, "result = document.querySelector('span').matches('.nope');")
            .AsBool.Should().BeFalse();
        Eval(runtime, "result = document.querySelector('span.title').closest('div.card').tagName;")
            .AsString.Should().Be("DIV");
        Eval(runtime, "result = document.querySelector('span').closest('.nope') === null;")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Query_selector_throws_syntax_error_on_invalid_selector()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function err(sel) {
                try { document.querySelector(sel); return ''; }
                catch (e) { return e.name; }
            }
            result = err('') + '|' + err('div::before.x');
        """).AsString.Should().Be("SyntaxError|SyntaxError");
    }

    [TestMethod]
    public void Navigator_user_agent_is_exposed()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = typeof navigator.userAgent === 'string' && navigator.userAgent.length > 0;")
            .AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Event_target_is_set_during_dispatch()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (lvl, msg) => errors.Add($"{lvl} {msg}");
        Eval(runtime, """
            var btn = document.createElement('button');
            document.body.appendChild(btn);
            var fired = 0;
            var ok = false;
            btn.addEventListener('t', function (e) {
                fired = fired + 1;
                ok = (e.target === btn);
            });
            btn.dispatchEvent(new Event('t'));
        """);
        errors.Should().BeEmpty();
        runtime.GetGlobal("fired").AsNumber.Should().Be(1);
        runtime.GetGlobal("ok").AsBool.Should().BeTrue();
    }

    [TestMethod]
    public void Host_side_listener_added_in_csharp_fires_on_dispatch_from_js()
    {
        var (runtime, doc) = BuildEnv();
        var hit = 0;
        var elt = doc.CreateElement("p");
        elt.SetAttribute("id", "x");
        doc.Body!.AppendChild(elt);
        elt.AddEventListener("ping", _ => hit++);

        Eval(runtime, "document.getElementById('x').dispatchEvent(new Event('ping'));");
        hit.Should().Be(1);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#dom-reporterror", "8.1.4.6")]
    public void ReportError_reaches_window_onerror_and_the_console()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(message);
            }
        };
        Eval(runtime, """
            var calls = [];
            window.onerror = function (message, source, line, column, error) {
                calls.push([message, source, line, column, error === thrown, this === window].join('|'));
            };
            var thrown = new RangeError('boom');
            var returned = reportError(thrown);
            result = calls.join(';') + '#' + String(returned);
        """).AsString.Should().Be("Uncaught RangeError: boom||0|0|true|true#undefined");
        errors.Should().ContainSingle().Which.Should().StartWith("Uncaught RangeError: boom");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#dfn-create-operation-function", "3.7.6 Operations")]
    public void Unqualified_EventTarget_methods_act_on_the_window()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var seen = [];
            function listener(e) { seen.push(e.type + ':' + (e.currentTarget === window)); }
            addEventListener('ping', listener);
            dispatchEvent(new Event('ping'));
            removeEventListener('ping', listener);
            window.dispatchEvent(new Event('ping'));
            result = seen.join();
            """).AsString.Should().Be("ping:true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#dom-reporterror", "8.1.4.6")]
    public void ReportError_requires_its_argument_and_accepts_any_value()
    {
        var (runtime, _) = BuildEnv();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(message);
            }
        };
        Eval(runtime, """
            var received = [];
            window.onerror = function (message, source, line, column, error) { received.push(String(error)); };
            var missing;
            try { reportError(); missing = 'no-throw'; } catch (e) { missing = e.constructor.name; }
            reportError(undefined);
            reportError('text');
            result = missing + '|' + received.join();
        """).AsString.Should().Be("TypeError|undefined,text");
        errors.Should().Equal("Uncaught undefined", "Uncaught text");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#dom-document-domain", "7.1.1.2")]
    [DataRow("https://www.Example.com:8443/path?q=1#frag", "www.example.com")]
    [DataRow("http://127.0.0.1:8088/todo/", "127.0.0.1")]
    [DataRow("about:blank", "")]
    [DataRow("data:text/html,x", "")]
    public void Document_domain_is_the_host_of_a_tuple_origin_and_empty_for_an_opaque_origin(string url, string expected)
    {
        var (runtime, _) = BuildEnv(url);
        Eval(runtime, """
            var descriptor = Object.getOwnPropertyDescriptor(Document.prototype, 'domain');
            result = [document.domain, typeof descriptor.get, typeof descriptor.set, descriptor.enumerable].join('|');
        """).AsString.Should().Be(expected + "|function|function|true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-referrer", "3.1.5")]
    public void Document_referrer_is_the_empty_string_when_no_referrer_is_recorded()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/page");
        Eval(runtime, """
            var descriptor = Object.getOwnPropertyDescriptor(Document.prototype, 'referrer');
            var thrown;
            try { descriptor.get.call({}); thrown = 'no-throw'; } catch (e) { thrown = e.constructor.name; }
            document.referrer = 'https://other.test/';
            result = [
                typeof document.referrer, document.referrer.length, document.referrer.indexOf('#'),
                document.implementation.createHTMLDocument('t').referrer.length,
                typeof descriptor.get, descriptor.set, descriptor.enumerable, descriptor.configurable, thrown
            ].join('|');
        """).AsString.Should().Be("string|0|-1|0|function||true|true|TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#dom-document-domain", "7.1.1.2")]
    public void Document_domain_is_empty_without_a_browsing_context()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, "result = document.implementation.createHTMLDocument('t').domain;").AsString.Should().Be("");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#dom-document-domain", "7.1.1.2")]
    public void Document_domain_setter_accepts_the_current_domain_and_rejects_other_values()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            function assign(target, value) {
                try { target.domain = value; return 'ok'; }
                catch (e) { return (e instanceof DOMException) + ':' + e.name; }
            }
            result = [
                assign(document, 'www.example.com'),
                assign(document, 'WWW.EXAMPLE.COM'),
                assign(document, 'other.test'),
                assign(document, 'com'),
                assign(document, ''),
                assign(document.implementation.createHTMLDocument('t'), 'www.example.com'),
                document.domain
            ].join('|');
        """).AsString.Should().Be(
            "ok|ok|true:SecurityError|true:SecurityError|true:SecurityError|true:SecurityError|www.example.com");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#dom-document-domain", "7.1.1.2")]
    public void Document_domain_setter_rejects_every_value_for_an_opaque_origin()
    {
        var (runtime, _) = BuildEnv("about:blank");
        Eval(runtime, """
            try { document.domain = ''; result = 'ok'; } catch (e) { result = e.name; }
        """).AsString.Should().Be("SecurityError");
    }

    // -- helpers ---------------------------------------------------------

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/system-state.html#dom-navigator-vendor", "8.9.1.1")]
    public void Navigator_reports_vendor_and_hardware_members_consistent_with_its_user_agent()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            result = [
                JSON.stringify(navigator.vendor), navigator.userAgent.includes('Chrome/'), navigator.userAgent.includes('AppleWebKit/'),
                typeof navigator.hardwareConcurrency, navigator.hardwareConcurrency >= 1,
                navigator.maxTouchPoints, navigator.pdfViewerEnabled, navigator.webdriver,
                typeof navigator.platform, navigator.cookieEnabled
            ].join('|');
        """).AsString.Should().Be("\"Google Inc.\"|true|true|number|true|0|false|false|string|true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/system-state.html#dom-navigator-vendor", "8.9.1.1")]
    [DataRow("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36", "Google Inc.")]
    [DataRow("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", "Apple Computer, Inc.")]
    [DataRow("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "")]
    public void Navigator_vendor_follows_the_engine_the_user_agent_string_claims(string userAgent, string expected)
    {
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, BuildDocument(), Js.Hosting.WindowState.Create("about:blank"),
            new WindowInstallOptions(UserAgent: userAgent));
        Eval(runtime, "result = navigator.vendor;").AsString.Should().Be(expected);
    }

    // Expected values are what Chrome, Safari and Firefox report for each user agent string.
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/system-state.html#dom-navigator-platform", "8.9.1.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/system-state.html#dom-navigator-appversion", "8.9.1.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/system-state.html#dom-navigator-oscpu", "8.9.1.1")]
    [DataRow(Net.StarlingHttpClientOptions.DefaultUserAgent,
        "MacIntel|5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36|Google Inc.|-")]
    [DataRow("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36",
        "Win32|5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36|Google Inc.|-")]
    [DataRow("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36",
        "Linux x86_64|5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36|Google Inc.|-")]
    [DataRow("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15",
        "MacIntel|5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15|Apple Computer, Inc.|-")]
    [DataRow("Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:140.0) Gecko/20100101 Firefox/140.0", "MacIntel|5.0 (Macintosh)||Intel Mac OS X 10.15")]
    [DataRow("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0", "Win32|5.0 (Windows)||Windows NT 10.0; Win64; x64")]
    [DataRow("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "Linux x86_64|5.0 (X11)||Linux x86_64")]
    public void Navigator_platform_fields_agree_with_the_user_agent_string(string userAgent, string expected)
    {
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, BuildDocument(), Js.Hosting.WindowState.Create("about:blank"),
            new WindowInstallOptions(UserAgent: userAgent));
        Eval(runtime, """
            result = [navigator.platform, navigator.appVersion, navigator.vendor, 'oscpu' in navigator ? navigator.oscpu : '-'].join('|');
            """).AsString.Should().Be(expected);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#dom-origin", "8.1.3.2")]
    [DataRow("https://www.Example.com/path?q=1#frag", "https://www.example.com", true)]
    [DataRow("https://example.com:8443/", "https://example.com:8443", true)]
    [DataRow("http://example.com:80/", "http://example.com", false)]
    [DataRow("http://127.0.0.1:8088/todo/", "http://127.0.0.1:8088", true)]
    [DataRow("http://localhost:3000/", "http://localhost:3000", true)]
    [DataRow("http://app.localhost/", "http://app.localhost", true)]
    [DataRow("http://127.example.com/", "http://127.example.com", false)]
    [DataRow("about:blank", "null", true)]
    [DataRow("file:///tmp/page.html", "null", true)]
    [DataRow("data:text/html,x", "null", false)]
    public void Window_origin_serializes_the_document_origin_and_isSecureContext_follows_its_url(string url, string origin, bool secure)
    {
        var (runtime, _) = BuildEnv(url);
        Eval(runtime, "result = [origin, window.origin === self.origin, isSecureContext, typeof isSecureContext].join('|');")
            .AsString.Should().Be($"{origin}|true|{(secure ? "true" : "false")}|boolean");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#Replaceable", "3.3.17")]
    public void Assigning_to_window_origin_replaces_it_with_a_data_property()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            'use strict';
            var before = Object.getOwnPropertyDescriptor(window, 'origin');
            var origin = 'https://cdn.example.net';
            var after = Object.getOwnPropertyDescriptor(window, 'origin');
            window.scrollX = 'mine';
            var result = [typeof before.get, typeof before.set, origin, window.origin, after.value, after.writable, 'get' in after, scrollX].join('|');
        """).AsString.Should().Be("function|function|https://cdn.example.net|https://cdn.example.net|https://cdn.example.net|true|false|mine");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#dfn-attribute-setter", "3.7.6")]
    public void Assigning_to_read_only_window_isSecureContext_keeps_the_accessor()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            var before = Object.getOwnPropertyDescriptor(window, 'isSecureContext');
            window.isSecureContext = 'mine';
            var after = Object.getOwnPropertyDescriptor(window, 'isSecureContext');
            var strictError = (function () {
                'use strict';
                try { window.isSecureContext = 'mine'; return 'none'; } catch (e) { return e.name; }
            })();
            var result = [typeof before.get, typeof before.set, isSecureContext, after.get === before.get, 'value' in after, strictError].join('|');
        """).AsString.Should().Be("function|undefined|true|true|false|TypeError");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-document-contenttype", "4.5")]
    public void Document_contentType_is_text_html_for_an_html_document()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            result = [
                document.contentType,
                document.implementation.createHTMLDocument('t').contentType,
                document.implementation.createDocument(null, 'root', null).contentType,
                document.implementation.createDocument('http://www.w3.org/2000/svg', 'svg', null).contentType
            ].join('|');
        """).AsString.Should().Be("text/html|text/html|application/xml|image/svg+xml");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-dir", "3.2.6.4")]
    public void Document_dir_reflects_the_dir_attribute_of_the_html_element()
    {
        var (runtime, doc) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            var seen = [JSON.stringify(document.dir)];
            document.documentElement.setAttribute('dir', 'RTL');
            seen.push(document.dir);
            document.documentElement.setAttribute('dir', 'sideways');
            seen.push(JSON.stringify(document.dir));
            document.dir = 'ltr';
            seen.push(document.dir, document.documentElement.getAttribute('dir'), document.documentElement.dir);
            var empty = document.implementation.createDocument(null, null, null);
            empty.dir = 'rtl';
            seen.push(JSON.stringify(empty.dir), empty.childNodes.length);
            result = seen.join('|');
        """).AsString.Should().Be("\"\"|rtl|\"\"|ltr|ltr|ltr|\"\"|0");
        doc.DocumentElement!.GetAttribute("dir").Should().Be("ltr");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-lastmodified", "3.1.5")]
    public void Document_lastModified_is_the_current_local_time_when_the_source_time_is_unknown()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        var before = DateTime.Now.AddSeconds(-1);
        var value = Eval(runtime, """
            var descriptor = Object.getOwnPropertyDescriptor(Document.prototype, 'lastModified');
            document.lastModified = 'ignored';
            result = [typeof descriptor.get, descriptor.set, document.lastModified].join('|');
        """).AsString;

        value.Should().StartWith("function||");
        var reported = DateTime.ParseExact(value["function||".Length..], "MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        reported.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now.AddSeconds(1));
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-document-scrollingelement", "5")]
    public void Document_scrollingElement_is_the_root_element_in_no_quirks_mode()
    {
        var (runtime, _) = BuildEnv("https://www.example.com/");
        Eval(runtime, """
            var descriptor = Object.getOwnPropertyDescriptor(Document.prototype, 'scrollingElement');
            var empty = document.implementation.createDocument(null, null, null);
            result = [
                document.scrollingElement === document.documentElement, empty.scrollingElement,
                typeof descriptor.get, descriptor.set
            ].join('|');
        """).AsString.Should().Be("true||function|");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-document-scrollingelement", "5")]
    public void Document_scrollingElement_is_the_body_in_quirks_mode_while_the_body_is_not_scrollable()
    {
        var doc = Starling.Html.HtmlParser.Parse("<html><body><p>x</p></body></html>");
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("https://www.example.com/"));
        Eval(runtime, """
            var seen = [document.compatMode, document.scrollingElement === document.body];
            document.body.remove();
            seen.push(document.scrollingElement);
            result = seen.join('|');
        """).AsString.Should().Be("BackCompat|true|");
    }

    private static (JsRuntime, Document) BuildEnv(string? url = null)
    {
        var doc = BuildDocument();
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create(url ?? "about:blank"));
        return (runtime, doc);
    }

    private static Document BuildDocument()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        return doc;
    }

    /// <summary>Appends <c>&lt;div class="card" data-role="panel"&gt;&lt;span class="title"/&gt;&lt;p data-x="1"/&gt;&lt;/div&gt;</c> to the body.</summary>
    private static void BuildCard(Document doc)
    {
        var card = doc.CreateElement("div");
        card.SetAttribute("class", "card");
        card.SetAttribute("data-role", "panel");
        var title = doc.CreateElement("span");
        title.SetAttribute("class", "title");
        var para = doc.CreateElement("p");
        para.SetAttribute("data-x", "1");
        card.AppendChild(title);
        card.AppendChild(para);
        doc.Body!.AppendChild(card);
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
