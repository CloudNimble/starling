// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Members that tools/Starling.IdlGen emits with no per-member code: reflected
/// attributes, event handler attributes and constants. Each test checks the
/// behavior and the object the member is on.
/// </summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#reflecting-content-attributes-in-idl-attributes", "2.6.1")]
public sealed class DeclarativeMembersTests
{
    [TestMethod]
    public void Reflected_attribute_is_on_the_interface_the_IDL_names()
    {
        Eval("""
            var has = Object.prototype.hasOwnProperty;
            result = [
                has.call(HTMLInputElement.prototype, 'maxLength'),
                has.call(HTMLTableCellElement.prototype, 'colSpan'),
                has.call(HTMLElement.prototype, 'title'),
                has.call(Element.prototype, 'ariaLabel'),
                'colSpan' in document.createElement('div'),
                'maxLength' in document.createElement('td')
            ].join();
        """).AsString.Should().Be("true,true,true,true,false,false");
    }

    [TestMethod]
    public void String_and_boolean_attributes_reflect_both_ways()
    {
        Eval("""
            var a = document.createElement('a');
            a.target = '_blank';
            var input = document.createElement('input');
            input.required = 1;
            var wasRequired = input.hasAttribute('required');
            input.required = 0;
            var label = document.createElement('label');
            label.htmlFor = 'x';
            var div = document.createElement('div');
            div.ariaLabel = 'name';
            var hadLabel = div.getAttribute('aria-label');
            div.ariaLabel = null;
            result = [
                a.getAttribute('target'), wasRequired, input.hasAttribute('required'),
                label.getAttribute('for'), hadLabel, div.hasAttribute('aria-label'), div.ariaLabel
            ].join();
        """).AsString.Should().Be("_blank,true,false,x,name,false,");
    }

    [TestMethod]
    public void Enumerated_attributes_return_canonical_values_and_preserve_the_written_spelling()
    {
        Eval("""
            var input = document.createElement('input');
            var img = document.createElement('img');
            var track = document.createElement('track');
            var form = document.createElement('form');
            var missing = track.kind;
            track.kind = ' chapters ';
            input.formMethod = 'DIALOG';
            input.type = 'unsupported';
            form.encoding = 'TEXT/PLAIN';
            img.crossOrigin = '';
            var anonymous = img.crossOrigin;
            img.crossOrigin = undefined;
            result = [missing, track.kind, input.formMethod, input.type, form.enctype,
                form.getAttribute('enctype'), anonymous, img.crossOrigin === null,
                img.hasAttribute('crossorigin')].join();
        """).AsString.Should().Be("subtitles,metadata,dialog,text,text/plain,TEXT/PLAIN,anonymous,true,false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#determine-the-target-of-an-event-handler", "8.1.8.1")]
    public void Body_and_frameset_share_the_active_documents_window_handlers()
    {
        Eval("""
            var body = document.createElement('body');
            var frameset = document.createElement('frameset');
            var inactive = document.implementation.createHTMLDocument('').body;
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var count = 0;
            function handle() { if (this === window) { count++; } }
            body.onhashchange = handle;
            frameset.onload = handle;
            inactive.onload = null;
            frame.contentDocument.body.onscroll = handle;
            window.dispatchEvent(new Event('hashchange'));
            window.dispatchEvent(new Event('load'));
            var shared = [window.onload === handle, body.onload === handle, frameset.onhashchange === handle];
            window.onload = null;
            frameset.onclick = handle;
            result = [count, shared.join(), frameset.onload === null, inactive.onload === null,
                window.onclick === null, Object.hasOwn(HTMLFrameSetElement.prototype, 'onhashchange'),
                Object.hasOwn(HTMLElement.prototype, 'onload'), frame.contentWindow.onscroll === handle,
                window.onscroll === null].join();
        """).AsString.Should().Be("2,true,true,true,true,true,true,true,true,true,true");
    }

    [TestMethod]
    public void Long_attributes_follow_the_limits_of_the_IDL()
    {
        // maxLength is limited to non-negative numbers with default -1.
        // colSpan is clamped to 1..1000 with default 1. rows is limited to
        // positive numbers with fallback and default 2. width on pre is a long.
        Eval("""
            var input = document.createElement('input');
            var before = input.maxLength;
            input.setAttribute('maxlength', '-5');
            var negative = input.maxLength;
            var threw = '';
            try { input.maxLength = -1; } catch (e) { threw = e.name; }
            input.maxLength = 7.9;
            var td = document.createElement('td');
            td.setAttribute('colspan', '5000');
            var clamped = td.colSpan;
            td.setAttribute('colspan', '0');
            var low = td.colSpan;
            td.setAttribute('colspan', ' +12abc');
            var area = document.createElement('textarea');
            area.rows = 0;
            var pre = document.createElement('pre');
            pre.setAttribute('width', '-3');
            result = [
                before, negative, threw, input.getAttribute('maxlength'),
                clamped, low, td.colSpan, area.rows, area.getAttribute('rows'), pre.width
            ].join();
        """).AsString.Should().Be("-1,-1,IndexSizeError,7,1000,1,12,2,2,-3");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-hidden", "6.1")]
    public void Hidden_returns_until_found_or_presence_and_removes_the_attribute_for_falsy_values()
    {
        Eval("""
            var div = document.createElement('div');
            var got = [div.hidden];
            div.setAttribute('hidden', 'UNTIL-found');
            got.push(div.hidden);
            div.setAttribute('hidden', 'yes');
            got.push(div.hidden);
            var removed = [false, '', null, 0, -0, NaN, undefined].map(function (v) {
                div.setAttribute('hidden', '');
                div.hidden = v;
                return div.hasAttribute('hidden');
            });
            var written = [true, 'Until-Found', 'false', '0', 1, {}, { toString: function () { return 'until-found'; } }].map(function (v) {
                div.removeAttribute('hidden');
                div.hidden = v;
                return '[' + div.getAttribute('hidden') + ']';
            });
            var threw = '';
            try { div.hidden = Symbol('s'); } catch (e) { threw = e.name; }
            result = [got.join(), removed.join(), written.join(), threw,
                Object.hasOwn(HTMLElement.prototype, 'hidden'),
                'hidden' in document.createElementNS('http://www.w3.org/2000/svg', 'g')].join('|');
        """).AsString.Should().Be(
            "false,until-found,true|false,false,false,false,false,false,false|"
            + "[],[until-found],[],[],[],[],[until-found]|TypeError|true|false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-tabindex", "6.6.3")]
    public void TabIndex_parses_the_attribute_and_defaults_by_element()
    {
        Eval("""
            var defaults = ['a', 'area', 'button', 'frame', 'iframe', 'input', 'object', 'select', 'textarea',
                'summary', 'div', 'span', 'details'].map(function (n) { return document.createElement(n).tabIndex; });
            var details = document.createElement('details');
            var first = document.createElement('summary');
            var second = document.createElement('summary');
            details.appendChild(document.createElement('p'));
            details.appendChild(first);
            details.appendChild(second);
            var svg = 'http://www.w3.org/2000/svg';
            var mathml = 'http://www.w3.org/1998/Math/MathML';
            var foreign = [document.createElementNS(svg, 'a').tabIndex, document.createElementNS(svg, 'g').tabIndex,
                document.createElementNS(svg, 'button').tabIndex, document.createElementNS(mathml, 'a').tabIndex,
                document.createElementNS(mathml, 'math').tabIndex];
            var div = document.createElement('div');
            var parsed = [' 7x', '-2147483648', '2147483648', 'abc', ''].map(function (v) {
                div.setAttribute('tabindex', v);
                return div.tabIndex;
            });
            var button = document.createElement('button');
            button.setAttribute('tabindex', 'abc');
            var invalidButton = button.tabIndex;
            div.tabIndex = 3.7;
            var three = div.getAttribute('tabindex');
            div.tabIndex = 2147483648;
            result = [defaults.join(), first.tabIndex + ',' + second.tabIndex, foreign.join(), parsed.join(),
                invalidButton, three, div.getAttribute('tabindex'),
                Object.hasOwn(HTMLElement.prototype, 'tabIndex'), Object.hasOwn(SVGElement.prototype, 'tabIndex'),
                Object.hasOwn(MathMLElement.prototype, 'tabIndex')].join('|');
        """).AsString.Should().Be(
            "0,0,0,0,0,0,0,0,0,-1,-1,-1,-1|0,-1|0,-1,-1,0,-1|7,-2147483648,-1,-1,-1|0|3|-2147483648|true|true|true");
    }

    [TestMethod]
    public void Url_attribute_resolves_against_the_document_base()
    {
        Eval("""
            var base = document.createElement('base');
            base.setAttribute('href', 'https://example.test/dir/');
            document.documentElement.appendChild(base);
            var link = document.createElement('link');
            var empty = link.href;
            link.href = 'a.css';
            result = [empty, link.href, link.getAttribute('href')].join();
        """).AsString.Should().Be(",https://example.test/dir/a.css,a.css");
    }

    [TestMethod]
    public void Token_list_attribute_is_the_same_object_and_forwards_a_string()
    {
        Eval("""
            var a = document.createElement('a');
            var list = a.relList;
            a.relList = 'noopener nofollow';
            list.add('external');
            result = [list === a.relList, list.length, a.getAttribute('rel'),
                'relList' in document.createElement('div')].join();
        """).AsString.Should().Be("true,3,noopener nofollow external,false");
    }

    [TestMethod]
    public void Element_attribute_finds_by_ID_and_keeps_an_explicit_element()
    {
        Eval("""
            var owner = document.createElement('div');
            var byId = document.createElement('span');
            byId.id = 'target';
            var explicit = document.createElement('p');
            document.body.appendChild(owner);
            document.body.appendChild(byId);
            document.body.appendChild(explicit);
            owner.setAttribute('aria-activedescendant', 'target');
            var first = owner.ariaActiveDescendantElement === byId;
            owner.ariaActiveDescendantElement = explicit;
            var second = owner.ariaActiveDescendantElement === explicit;
            var attr = owner.getAttribute('aria-activedescendant');
            explicit.remove();
            var third = owner.ariaActiveDescendantElement;
            owner.ariaActiveDescendantElement = null;
            result = [first, second, attr, third, owner.hasAttribute('aria-activedescendant')].join();
        """).AsString.Should().Be("true,true,,,false");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-sequence", "3.2.26 Sequences")]
    public void Element_array_attributes_take_any_iterable_and_reject_other_values()
    {
        Eval("""
            var owner = document.createElement('div');
            var a = document.createElement('span');
            var b = document.createElement('p');
            document.body.append(owner, a, b);
            function rejects(target, name, value) {
              try { target[name] = value; return 'set'; } catch (e) { return e instanceof TypeError ? 'TypeError' : e.name; }
            }
            customElements.define('x-element-array', class extends HTMLElement {});
            var internals = document.createElement('x-element-array').attachInternals();
            var rejected = [a, 'ab', 1, { length: 1, 0: a }, [1]].map(function (v) {
              return rejects(owner, 'ariaControlsElements', v) + '/' + rejects(internals, 'ariaOwnsElements', v);
            });
            owner.ariaControlsElements = new Set([a, b]);
            owner.ariaDescribedByElements = (function* () { yield b; })();
            result = rejected.join() + ';' + owner.ariaControlsElements.length + ',' + (owner.ariaDescribedByElements[0] === b);
        """).AsString.Should().Be("TypeError/TypeError,TypeError/TypeError,TypeError/TypeError,TypeError/TypeError,TypeError/TypeError;2,true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#event-handler-idl-attributes", "8.1.8.2")]
    public void Event_handler_attributes_are_on_the_objects_that_include_the_mixins()
    {
        Eval("""
            var has = Object.prototype.hasOwnProperty;
            result = [
                has.call(HTMLElement.prototype, 'onclick'),
                has.call(SVGElement.prototype, 'onclick'),
                has.call(MathMLElement.prototype, 'onclick'),
                has.call(Document.prototype, 'onclick'),
                has.call(globalThis, 'onclick'),
                has.call(globalThis, 'onhashchange'),
                has.call(Element.prototype, 'onclick'),
                has.call(Element.prototype, 'onfullscreenchange'),
                has.call(HTMLElement.prototype, 'onhashchange')
            ].join();
        """).AsString.Should().Be("true,true,true,true,true,true,false,true,false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#event-handler-idl-attributes", "8.1.8.2")]
    public void Window_and_document_event_handlers_run()
    {
        Eval("""
            var log = [];
            window.onhashchange = function (e) {
                log.push('window:' + e.type + ':' + (this === window) + ':' + (e.currentTarget === window));
            };
            document.onclick = function (e) { log.push('document:' + e.type); };
            window.dispatchEvent(new Event('hashchange'));
            document.body.dispatchEvent(new Event('click', { bubbles: true }));
            window.onhashchange = null;
            window.dispatchEvent(new Event('hashchange'));
            result = log.join() + '|' + window.onhashchange;
        """).AsString.Should().Be("window:hashchange:true:true,document:click|null");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#report-an-exception", "8.1.4.6")]
    public void An_exception_in_a_listener_reaches_window_onerror()
    {
        Eval("""
            var calls = [];
            window.onerror = function (message, source, line, column, error) { calls.push(typeof message + '|' + (error instanceof RangeError)); };
            var div = document.createElement('div');
            div.addEventListener('click', function () { throw new RangeError('boom'); });
            div.dispatchEvent(new Event('click'));
            result = calls.join();
        """).AsString.Should().Be("string|true");
    }

    [TestMethod]
    [Spec("touch-events", "https://w3c.github.io/touch-events/#conditionally-exposing-legacy-touch-event-apis", "9")]
    public void Legacy_touch_handlers_are_not_exposed_without_touch_input()
    {
        Eval("""
            result = ['ontouchstart' in window, 'ontouchstart' in document,
                'ontouchstart' in document.documentElement, 'onpointerdown' in window].join();
        """).AsString.Should().Be("false,false,false,true");
    }

    [TestMethod]
    public void Constants_are_on_the_interface_object_and_its_prototype()
    {
        Eval("""
            var d = Object.getOwnPropertyDescriptor(HTMLMediaElement, 'HAVE_ENOUGH_DATA');
            result = [
                d.value, d.writable, d.enumerable, d.configurable,
                HTMLMediaElement.prototype.NETWORK_NO_SOURCE,
                document.createElement('video').HAVE_METADATA,
                KeyboardEvent.DOM_KEY_LOCATION_NUMPAD, WheelEvent.DOM_DELTA_PAGE,
                HTMLTrackElement.ERROR
            ].join();
        """).AsString.Should().Be("4,false,true,false,3,1,3,2,3");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/links.html#htmlhyperlinkelementutils", "4.6.6")]
    public void Hyperlink_members_decompose_and_rewrite_href()
    {
        Eval("""
            var a = document.createElement('a');
            a.href = 'https://user:pw@site.example:8080/p/q?x=1#frag';
            var parts = [a.href, a.origin, a.protocol, a.username, a.password, a.host, a.hostname, a.port,
                a.pathname, a.search, a.hash, String(a)];
            a.protocol = 'http:';
            a.hostname = 'other.example';
            a.port = '80';
            a.pathname = 'r s';
            a.search = '?y=2';
            a.hash = 'h';
            a.username = '';
            a.password = '';
            var area = document.createElement('area');
            area.href = 'rel/path';
            var none = document.createElement('a');
            none.protocol = 'https:';
            var mail = document.createElement('a');
            mail.href = 'mailto:x@site.example';
            mail.host = 'ignored.example';
            result = [parts.join(' '), a.getAttribute('href'), area.href, area.origin,
                none.protocol + none.host + none.href + none.hasAttribute('href'), mail.href, mail.origin,
                Object.hasOwn(HTMLAnchorElement.prototype, 'toString'), Object.hasOwn(HTMLAreaElement.prototype, 'origin')].join('|');
        """).AsString.Should().Be(
            "https://user:pw@site.example:8080/p/q?x=1#frag https://site.example:8080 https: user pw site.example:8080"
            + " site.example 8080 /p/q ?x=1 #frag https://user:pw@site.example:8080/p/q?x=1#frag"
            + "|http://other.example/r%20s?y=2#h|http://example.test:8000/dir/rel/path|http://example.test:8000"
            + "|:false|mailto:x@site.example|null|true|true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#reflecting-content-attributes-in-idl-attributes", "2.6.1")]
    public void Url_attribute_resolves_an_empty_value_and_a_scheme_relative_value()
    {
        Eval("""
            var img = document.createElement('img');
            img.setAttribute('src', '');
            var empty = img.src;
            img.src = '//site.example/path???@#l';
            result = [empty, img.src].join('|');
        """).AsString.Should().Be("http://example.test:8000/dir/page.html|http://site.example/path???@#l");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#dom-fs-action", "4.10.18.6")]
    public void Form_action_and_base_href_default_to_the_document_URL()
    {
        Eval("""
            var form = document.createElement('form');
            var missing = form.action;
            form.setAttribute('action', '');
            var empty = form.action;
            var button = document.createElement('button');
            button.formAction = 'go';
            var input = document.createElement('input');
            var base = document.createElement('base');
            var baseMissing = base.href;
            base.setAttribute('href', 'b/');
            document.documentElement.appendChild(base);
            var other = document.createElement('base');
            other.setAttribute('href', 'c/');
            result = [missing, empty, button.formAction, input.formAction, baseMissing, base.href, other.href].join('|');
        """).AsString.Should().Be(
            "http://example.test:8000/dir/page.html|http://example.test:8000/dir/page.html|http://example.test:8000/dir/b/go"
            + "|http://example.test:8000/dir/page.html|http://example.test:8000/dir/page.html|http://example.test:8000/dir/b/"
            + "|http://example.test:8000/dir/c/");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/common-microsyntaxes.html#rules-for-parsing-integers", "2.3.4.1")]
    public void Negative_zero_parses_as_zero_and_a_full_stop_may_precede_the_exponent()
    {
        Eval("""
            var div = document.createElement('div');
            div.setAttribute('tabindex', '-0');
            var img = document.createElement('img');
            img.setAttribute('hspace', '-0');
            var progress = document.createElement('progress');
            progress.setAttribute('max', '1.e2');
            var hundred = progress.max;
            progress.setAttribute('max', '2.');
            var two = progress.max;
            progress.setAttribute('max', '.e2');
            result = [Object.is(div.tabIndex, 0), Object.is(img.hspace, 0), hundred, two, progress.max].join();
        """).AsString.Should().Be("true,true,100,2,1");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#the-meter-element", "4.10.14")]
    public void Form_members_follow_their_element_rules()
    {
        Eval("""
            var input = document.createElement('input');
            var size = input.size;
            var threw = '';
            try { input.size = 0; } catch (e) { threw = e.name; }
            var button = document.createElement('button');
            var types = ['', 'RESET', 'bogus', 'button'].map(function (v) { button.setAttribute('type', v); return button.type; });
            var meter = document.createElement('meter');
            meter.setAttribute('min', '5');
            var clamped = [meter.min, meter.max, meter.value, meter.low, meter.high, meter.optimum];
            meter.value = 2.5;
            var option = document.createElement('option');
            option.innerHTML = ' a \n <script>x</scr' + 'ipt> <b>b</b> ';
            var text = [option.label, option.value];
            option.label = 'L';
            var autocomplete = [' Section-x Shipping Street-Address ', 'nonsense', 'off', 'home tel webauthn', 'home street-address']
                .map(function (v) { input.setAttribute('autocomplete', v); return '[' + input.autocomplete + ']'; });
            input.type = 'hidden';
            input.setAttribute('autocomplete', 'on');
            var hidden = input.autocomplete;
            result = [size, threw, types.join(), clamped.join(), meter.getAttribute('value'), text.join(), option.getAttribute('label'),
                autocomplete.join(), '[' + hidden + ']', typeof document.createElement('textarea').autocomplete].join('|');
        """).AsString.Should().Be(
            "20|IndexSizeError|submit,reset,submit,button|5,5,5,5,5,5|2.5|a b,a b|L"
            + "|[section-x shipping street-address],[],[off],[home tel webauthn],[]|[]|string");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/obsolete.html#dom-document-fgcolor", "16.3.1")]
    public void Embedded_content_metadata_and_legacy_members_reflect()
    {
        Eval("""
            var canvas = document.createElement('canvas');
            var defaults = [canvas.width, canvas.height];
            canvas.width = 7;
            var link = document.createElement('link');
            link.setAttribute('as', 'AUDIO');
            var iframe = document.createElement('iframe');
            iframe.srcdoc = '<p>x';
            var style = document.createElement('style');
            style.setAttribute('nonce', 'a');
            style.nonce = 'b';
            var nonces = [style.nonce, style.getAttribute('nonce')];
            style.setAttribute('nonce', 'c');
            nonces.push(style.nonce);
            document.fgColor = 'red';
            document.bgColor = null;
            var table = document.createElement('table');
            table.bgColor = null;
            var img = document.createElement('img');
            img.width = 5;
            result = [defaults.join(), canvas.getAttribute('width'), link.as, iframe.getAttribute('srcdoc'), nonces.join(),
                document.body.getAttribute('text'), '[' + document.body.getAttribute('bgcolor') + ']', document.fgColor,
                '[' + table.getAttribute('bgcolor') + ']', img.getAttribute('width'), img.width].join('|');
        """).AsString.Should().Be("300,150|7|audio|<p>x|b,a,c|red|[]|red|[]|5|0");
    }

    private const string DocumentUrl = "http://example.test:8000/dir/page.html";

    private static JsValue Eval(string source)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create(DocumentUrl));
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
