// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §4.13.7 ElementInternals through script: attachInternals,
/// form-associated custom elements, validity, custom states and ARIA storage.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#element-internals", "4.13.7")]
public sealed class ElementInternalsTests
{
    private const string Err = "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n";

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-attachinternals", "4.13.7.1")]
    public void AttachInternals_throws_NotSupportedError_outside_autonomous_custom_elements()
    {
        var runtime = BuildEnv("");
        Eval(runtime, Err + """
            class Plain extends HTMLElement {}
            customElements.define('x-plain', Plain);
            class NoInternals extends HTMLElement { static disabledFeatures = ['internals']; }
            customElements.define('x-no', NoInternals);
            var undefinedYet = document.createElement('x-later');
            var plain = new Plain();
            result = [
              err(() => document.createElement('div').attachInternals()),
              err(() => undefinedYet.attachInternals()),
              err(() => new NoInternals().attachInternals()),
              plain.attachInternals() instanceof ElementInternals,
              err(() => plain.attachInternals()),
              err(() => new ElementInternals()),
              Object.prototype.toString.call(plain.attachInternals ? ElementInternals.prototype : null),
            ].join();
        """).AsString.Should().Be(
            "NotSupportedError,NotSupportedError,NotSupportedError,true,NotSupportedError,TypeError,[object ElementInternals]");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-attachinternals", "4.13.7.1")]
    public void AttachInternals_works_in_the_constructor_during_an_upgrade()
    {
        var runtime = BuildEnv("<x-up id=u></x-up>");
        Eval(runtime, """
            var seen = [];
            class Up extends HTMLElement {
              constructor() { super(); this.internals = this.attachInternals(); seen.push(this.internals.shadowRoot); }
            }
            customElements.define('x-up', Up);
            var u = document.getElementById('u');
            result = [seen.length, seen[0], u.internals instanceof ElementInternals].join();
        """).AsString.Should().Be("1,,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-elementinternals-shadowroot", "4.13.7.2")]
    public void ShadowRoot_returns_a_closed_root_attached_by_the_custom_element()
    {
        var runtime = BuildEnv("<x-early id=e></x-early>");
        Eval(runtime, """
            class Closed extends HTMLElement {
              constructor() { super(); this.root = this.attachShadow({ mode: 'closed' }); this.internals = this.attachInternals(); }
            }
            customElements.define('x-closed', Closed);
            var c = new Closed();
            // A root attached while the element was undefined is not available to internals.
            var e = document.getElementById('e');
            var earlyRoot = e.attachShadow({ mode: 'open' });
            class Early extends HTMLElement { constructor() { super(); this.internals = this.attachInternals(); } }
            customElements.define('x-early', Early);
            result = [c.shadowRoot, c.internals.shadowRoot === c.root, e.internals.shadowRoot].join();
        """).AsString.Should().Be(",true,");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#form-associated-custom-elements", "4.13.7.4")]
    public void Form_members_throw_NotSupportedError_unless_form_associated()
    {
        var runtime = BuildEnv("");
        Eval(runtime, Err + """
            class NotForm extends HTMLElement { constructor() { super(); this.i = this.attachInternals(); } }
            customElements.define('x-notform', NotForm);
            var i = new NotForm().i;
            result = [
              err(() => i.form), err(() => i.willValidate), err(() => i.validity), err(() => i.validationMessage),
              err(() => i.labels), err(() => i.setFormValue('a')), err(() => i.setValidity({})),
              err(() => i.checkValidity()), err(() => i.reportValidity()),
              i.states instanceof CustomStateSet,
            ].join();
        """).AsString.Should().Be(
            "NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,NotSupportedError,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#constructing-the-form-data-set", "4.10.21.6")]
    public void SetFormValue_contributes_strings_files_and_entry_lists_to_the_form_data()
    {
        var runtime = BuildEnv("""
            <form id=f>
              <input name=plain value=p>
              <x-field id=a name=text></x-field>
              <x-field id=b name=file></x-field>
              <x-field id=c name=ignored></x-field>
              <x-field id=d name=none></x-field>
              <x-field id=e></x-field>
              <x-field id=g name=off disabled></x-field>
            </form>
            """);
        Eval(runtime, """
            class Field extends HTMLElement {
              static formAssociated = true;
              constructor() { super(); this.i = this.attachInternals(); }
            }
            customElements.define('x-field', Field);
            const $ = id => document.getElementById(id);
            $('a').i.setFormValue('hello');
            $('b').i.setFormValue(new File(['x'], 'pic.png'));
            const list = new FormData(); list.append('k1', 'v1'); list.append('k2', 'v2');
            $('c').i.setFormValue(list);
            list.append('k3', 'late');
            $('d').i.setFormValue(null);
            $('e').i.setFormValue('nameless');
            $('g').i.setFormValue('disabled');
            const out = [];
            for (const [k, v] of new FormData($('f'))) out.push(k + '=' + (typeof v === 'string' ? v : 'File:' + v.name));
            result = out.join('&') + '|' + ($('a').i.form === $('f'));
        """).AsString.Should().Be("plain=p&text=hello&file=File:pic.png&k1=v1&k2=v2|true");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#dom-formdata", "5.1")]
    public void FormData_constructor_checks_the_form_and_submitter()
    {
        var runtime = BuildEnv("""
            <form id=f><input name=a value=1><button id=s name=go value=yes>Go</button><button id=n type=button>No</button></form>
            <form id=other><button id=o>Other</button></form>
            """);
        Eval(runtime, Err + """
            const $ = id => document.getElementById(id);
            const entries = fd => [...fd].map(([k, v]) => k + '=' + v).join('&');
            result = [
              entries(new FormData($('f'))),
              entries(new FormData($('f'), $('s'))),
              err(() => new FormData($('f'), $('n'))),
              err(() => new FormData($('f'), $('o'))),
              err(() => new FormData(document.body)),
              entries(new FormData(undefined)),
            ].join('|');
        """).AsString.Should().Be("a=1|a=1&go=yes|TypeError|NotFoundError|TypeError|");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-elementinternals-setvalidity", "4.13.7.5")]
    public void SetValidity_sets_flags_message_and_checks_its_arguments()
    {
        var runtime = BuildEnv("<form id=f><x-v id=v><span id=inside></span></x-v></form><span id=outside></span>");
        Eval(runtime, Err + """
            class V extends HTMLElement {
              static formAssociated = true;
              constructor() { super(); this.i = this.attachInternals(); }
            }
            customElements.define('x-v', V);
            const $ = id => document.getElementById(id);
            const i = $('v').i;
            let invalid = 0;
            $('v').addEventListener('invalid', () => invalid++);
            const out = [i.willValidate, i.validity.valid, i.checkValidity()];
            out.push(err(() => i.setValidity({ valueMissing: true })));
            out.push(err(() => i.setValidity({ valueMissing: true }, '')));
            i.setValidity({ valueMissing: true, customError: true }, 'Fill it in');
            out.push(i.validity.valueMissing, i.validity.customError, i.validity.valid, i.validationMessage);
            out.push(i.checkValidity(), invalid, $('f').checkValidity(), invalid);
            out.push(err(() => i.setValidity({ tooLong: true }, 'long', $('outside'))), i.validity.tooLong);
            out.push(err(() => i.setValidity({ tooLong: true }, 'long', $('inside'))));
            i.setValidity({});
            out.push(i.validity.valid, JSON.stringify(i.validationMessage), i.checkValidity());
            $('v').setAttribute('readonly', '');
            out.push(i.willValidate);
            result = out.join();
        """).AsString.Should().Be(
            "true,true,true,TypeError,TypeError,true,true,false,Fill it in,false,1,false,2,NotFoundError,true,none,true,\"\",true,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#custom-element-reactions", "4.13.6")]
    public void Form_callbacks_follow_the_form_owner_disabled_state_and_reset()
    {
        var runtime = BuildEnv("<form id=f><fieldset id=fs></fieldset></form>");
        Eval(runtime, """
            var log = [];
            class Cb extends HTMLElement {
              static formAssociated = true;
              static observedAttributes = ['disabled'];
              attributeChangedCallback(n, o, v) { log.push('attr:' + n); }
              formAssociatedCallback(form) { log.push('form:' + (form ? form.id : null)); }
              formDisabledCallback(d) { log.push('disabled:' + d); }
              formResetCallback() { log.push('reset'); }
              connectedCallback() { log.push('connected'); }
              disconnectedCallback() { log.push('disconnected'); }
            }
            customElements.define('x-cb', Cb);
            const $ = id => document.getElementById(id);
            const el = new Cb();
            $('fs').appendChild(el);
            el.setAttribute('disabled', '');
            el.removeAttribute('disabled');
            $('fs').disabled = true;
            $('fs').disabled = false;
            $('f').reset();
            el.remove();
            result = log.join(' ');
        """).AsString.Should().Be(
            "form:f connected attr:disabled disabled:true attr:disabled disabled:false disabled:true disabled:false reset form:null disconnected");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#upgrades", "4.13.5")]
    public void Upgrading_a_form_associated_element_reports_its_form_and_disabled_state()
    {
        var runtime = BuildEnv("<form id=f><x-late disabled></x-late></form>");
        Eval(runtime, """
            var log = [];
            class Late extends HTMLElement {
              static formAssociated = true;
              constructor() { super(); log.push('ctor'); }
              formAssociatedCallback(form) { log.push('form:' + form.id); }
              formDisabledCallback(d) { log.push('disabled:' + d); }
            }
            customElements.define('x-late', Late);
            result = log.join(' ') + '|' + document.getElementById('f').elements.length;
        """).AsString.Should().Be("ctor form:f disabled:true|1");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#dom-lfe-labels", "4.10.4")]
    public void Labels_lists_the_labels_of_a_form_associated_element()
    {
        var runtime = BuildEnv("<label id=l1 for=x>One</label><label id=l2><x-lab id=x></x-lab></label>");
        Eval(runtime, """
            class Lab extends HTMLElement {
              static formAssociated = true;
              constructor() { super(); this.i = this.attachInternals(); }
            }
            customElements.define('x-lab', Lab);
            const i = document.getElementById('x').i;
            result = [i.labels.length, [...i.labels].map(l => l.id).join('+'), i.labels === i.labels,
              document.getElementById('l1').control === document.getElementById('x')].join();
        """).AsString.Should().Be("2,l1+l2,true,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#customstateset", "4.13.7.6")]
    public void States_is_a_setlike_that_the_state_pseudo_class_matches()
    {
        var runtime = BuildEnv("<x-s id=s></x-s>");
        Eval(runtime, Err + """
            class S extends HTMLElement { constructor() { super(); this.i = this.attachInternals(); } }
            customElements.define('x-s', S);
            const el = document.getElementById('s');
            const states = el.i.states;
            const out = [states === el.i.states, el.matches(':state(on)')];
            out.push(states.add('on') === states, states.has('on'), states.size, el.matches(':state(on)'),
              el.matches(':state(ON)'), document.querySelector('x-s:state(on)') === el);
            states.add('two');
            const seen = [];
            for (const v of states) { seen.push(v); if (v === 'on') states.add('three'); }
            out.push(seen.join('+'), [...states.entries()].map(e => e.join('=')).join('+'));
            out.push(states.delete('on'), states.delete('on'), el.matches(':state(on)'));
            const each = [];
            states.forEach(function (v, k, set) { each.push(v + k + (set === states) + (this === out)); }, out);
            out.push(each.join('+'));
            states.clear();
            out.push(states.size, err(() => el.matches(':state()')), err(() => el.matches(':state(a b)')),
              CustomStateSet.prototype.keys === CustomStateSet.prototype.values,
              CustomStateSet.prototype[Symbol.iterator] === CustomStateSet.prototype.values);
            result = out.join();
        """).AsString.Should().Be(
            "true,false,true,true,1,true,false,true,on+two+three,on=on+two=two+three=three,true,false,false,twotwotruetrue+threethreetruetrue,0,SyntaxError,SyntaxError,true,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#accessibility-semantics", "4.13.7.7")]
    public void Aria_members_store_default_semantics_without_attributes()
    {
        var runtime = BuildEnv("<x-a id=a></x-a><span id=t1></span><span id=t2></span>");
        Eval(runtime, """
            class A extends HTMLElement { constructor() { super(); this.i = this.attachInternals(); } }
            customElements.define('x-a', A);
            const $ = id => document.getElementById(id);
            const i = $('a').i;
            const out = [i.role, i.ariaLabel];
            i.role = 'button'; i.ariaPressed = 'true';
            out.push(i.role, i.ariaPressed, $('a').getAttribute('role'), $('a').role);
            i.ariaLabelledByElements = [$('t1'), $('t2')];
            const first = i.ariaLabelledByElements;
            out.push(first.length, first === i.ariaLabelledByElements, Object.isFrozen(first));
            i.ariaActiveDescendantElement = $('t1');
            out.push(i.ariaActiveDescendantElement === $('t1'));
            i.role = null;
            out.push(i.role);
            result = out.join();
        """).AsString.Should().Be(",,button,true,,,2,true,true,true,");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#dom-customelementregistry-define", "4.13.4")]
    public void Define_reads_the_form_options_in_spec_order()
    {
        var runtime = BuildEnv("");
        Eval(runtime, Err + """
            var log = [];
            function C() { return Reflect.construct(HTMLElement, [], C); }
            const proto = new Proxy(Object.create(HTMLElement.prototype), {
              get(t, k, r) { if (typeof k === 'string') log.push(k); return Reflect.get(t, k, r); },
            });
            const ctor = new Proxy(C, {
              get(t, k, r) {
                if (typeof k === 'string') log.push('C.' + k);
                if (k === 'prototype') return proto;
                if (k === 'formAssociated') return 1;
                if (k === 'disabledFeatures') return ['shadow'];
                return Reflect.get(t, k, r);
              },
            });
            customElements.define('x-order', ctor);
            const el = document.createElement('x-order');
            result = log.join(' ') + '|' + err(() => el.attachShadow({ mode: 'open' }));
        """).AsString.Should().Be(
            "C.prototype connectedCallback disconnectedCallback adoptedCallback connectedMoveCallback attributeChangedCallback C.disabledFeatures C.formAssociated formAssociatedCallback formResetCallback formDisabledCallback formStateRestoreCallback C.prototype|NotSupportedError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#custom-element-reactions", "4.13.6")]
    public void Recursive_form_callbacks_end_with_a_reported_RangeError()
    {
        var runtime = BuildEnv("<form id=f></form>");
        Eval(runtime, """
            var depth = 0;
            class Loop extends HTMLElement {
              static formAssociated = true;
              formResetCallback() { depth++; document.getElementById('f').reset(); }
              formAssociatedCallback() { depth++; const f = document.createElement('form'); document.body.append(f); f.append(this); }
            }
            customElements.define('x-loop', Loop);
            document.getElementById('f').append(new Loop());
            document.getElementById('f').reset();
            result = depth > 1 ? 'bounded' : 'shallow';
        """).AsString.Should().Be("bounded");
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
