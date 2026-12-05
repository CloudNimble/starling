// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class HtmlFormsBindingTests
{
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-attributes", "3.7.6")]
    [SpecFact]
    public void Value_is_an_accessor_on_HTMLInputElement_prototype_and_its_native_setter_works()
    {
        Run("""
            var d = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
            var i = document.createElement('input');
            d.set.call(i, 'native');
            result = [typeof d.get, typeof d.set, d.enumerable, d.configurable,
                      i.value, Element.prototype.hasOwnProperty('value'),
                      HTMLElement.prototype.hasOwnProperty('click')].join();
            """).Should().Be("function,function,true,true,native,false,true");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#dfn-attribute-getter", "3.7.6")]
    [SpecFact]
    public void Input_accessor_called_on_another_element_throws_TypeError()
    {
        Run("""
            var get = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').get;
            try { get.call(document.createElement('div')); result = 'no throw'; }
            catch (e) { result = e instanceof TypeError; }
            """).Should().Be("true");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-dataset", "3.2.6.6")]
    [SpecFact]
    public void Dataset_maps_camel_case_names_and_rejects_invalid_names()
    {
        Run("""
            var d = document.createElement('div');
            d.dataset.fooBar = 'x';
            var attr = d.getAttribute('data-foo-bar');
            var syntax = '';
            try { d.dataset['a-b'] = 'y'; } catch (e) { syntax = e.name; }
            delete d.dataset.fooBar;
            result = [attr, syntax, d.hasAttribute('data-foo-bar'), d.dataset instanceof DOMStringMap,
                      d.dataset === d.dataset, 'dataset' in document.createElementNS(null, 'x')].join();
            """).Should().Be("x,SyntaxError,false,true,true,false");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/svg.html#svg-0", "4.8.16")]
    [SpecFact]
    public void Svg_and_MathML_elements_keep_dataset_style_and_focus()
    {
        Run("""
            var s = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
            var m = document.createElementNS('http://www.w3.org/1998/Math/MathML', 'math');
            s.dataset.k = '1';
            result = [s.getAttribute('data-k'), typeof s.style, typeof s.focus, typeof m.dataset, typeof m.blur].join();
            """).Should().Be("1,object,function,object,function");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#concept-input-checked-dirty-flag", "4.10.5")]
    [SpecFact]
    public void Checked_and_value_follow_attributes_until_dirty()
    {
        Run("""
            var c = document.createElement('input');
            c.type = 'checkbox';
            c.setAttribute('checked', '');
            var before = c.checked;
            c.checked = false;
            c.setAttribute('checked', '');
            var t = document.createElement('input');
            t.defaultValue = 'a';
            var v1 = t.value;
            t.value = 'b';
            t.defaultValue = 'c';
            result = [before, c.checked, v1, t.value, t.defaultValue].join();
            """).Should().Be("true,false,a,b,c");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#dom-input-valueasnumber", "4.10.5.4")]
    [SpecFact]
    public void ValueAsNumber_stepUp_and_valueAsDate_convert_values()
    {
        Run("""
            var n = document.createElement('input');
            n.type = 'number';
            n.step = '2';
            n.valueAsNumber = 3;
            n.stepUp();
            var d = document.createElement('input');
            d.type = 'date';
            d.valueAsDate = new Date(Date.UTC(2024, 1, 29));
            var err = '';
            try { document.createElement('input').valueAsNumber = 1; } catch (e) { err = e.name; }
            var inf = '';
            try { n.valueAsNumber = Infinity; } catch (e) { inf = e instanceof TypeError; }
            result = [n.value, d.value, d.valueAsDate.getTime() === Date.UTC(2024, 1, 29), err, inf].join();
            """).Should().Be("4,2024-02-29,true,InvalidStateError,true");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#dom-textarea/input-selectionstart", "4.10.18.8")]
    [SpecFact]
    public void Selection_api_throws_InvalidStateError_for_inapplicable_types()
    {
        Run("""
            var i = document.createElement('input');
            i.type = 'checkbox';
            var name = '';
            try { i.selectionStart = 0; } catch (e) { name = e.name; }
            var t = document.createElement('textarea');
            t.value = 'hello';
            t.setRangeText('J', 0, 1, 'select');
            result = [i.selectionStart, name, t.value, t.selectionStart, t.selectionEnd].join();
            """).Should().Be(",InvalidStateError,Jello,0,1");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#the-select-element", "4.10.7")]
    [SpecFact]
    public void Select_options_collection_adds_removes_and_indexes()
    {
        Run("""
            var s = document.createElement('select');
            var a = new Option('A', 'a');
            s.add(a);
            s.options.add(new Option('B', 'b'));
            s[2] = new Option('C', 'c');
            var len = s.length;
            s.value = 'b';
            var idx = s.selectedIndex;
            s.remove(0);
            s.options.length = 1;
            result = [len, idx, s.options instanceof HTMLOptionsCollection, s.options instanceof HTMLCollection,
                      s.options === s.options, s.length, s[0].value, s.selectedOptions[0].value].join();
            """).Should().Be("3,1,true,true,true,1,b,b");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#htmlformcontrolscollection", "2.7.2.2")]
    [SpecFact]
    public void Form_elements_returns_RadioNodeList_for_shared_names()
    {
        Run("""
            document.body.innerHTML = '<form><input type=radio name=r value=1><input type=radio name=r value=2 checked><input name=q></form>';
            var f = document.forms[0];
            var list = f.elements.r;
            list.value = '1';
            result = [list instanceof RadioNodeList, list.length, f.elements[0].checked, f.q === f.elements.q,
                      f[2] === f.elements[2], f.length, document.forms instanceof HTMLCollection].join();
            """).Should().Be("true,2,true,true,true,3,true");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#the-constraint-validation-api", "4.10.20.3")]
    [SpecFact]
    public void Validity_reports_pattern_and_required_and_fires_invalid()
    {
        Run("""
            var i = document.createElement('input');
            i.required = true;
            var fired = 0;
            i.addEventListener('invalid', function () { fired++; });
            var missing = i.validity.valueMissing;
            i.pattern = '[a-z]+';
            i.value = 'ABC';
            var mismatch = i.validity.patternMismatch;
            var ok = i.checkValidity();
            i.value = 'abc';
            result = [missing, mismatch, ok, fired, i.validity.valid, i.validity instanceof ValidityState,
                      i.validity === i.validity].join();
            """).Should().Be("true,true,false,1,true,true,true");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#dom-form-requestsubmit", "4.10.21.3")]
    [SpecFact]
    public void RequestSubmit_fires_SubmitEvent_with_submitter()
    {
        Run("""
            document.body.innerHTML = '<form><button id=b>Go</button><input id=t></form>';
            var f = document.forms[0];
            var seen = '';
            f.addEventListener('submit', function (e) {
              seen = (e instanceof SubmitEvent) + ':' + (e.submitter === document.getElementById('b'));
              e.preventDefault();
            });
            f.requestSubmit(document.getElementById('b'));
            var err = '';
            try { f.requestSubmit(document.getElementById('t')); } catch (e) { err = e instanceof TypeError; }
            var made = new SubmitEvent('submit', { submitter: document.getElementById('b') });
            result = [seen, err, made.submitter.id].join();
            """).Should().Be("true:true,true,b");
    }

    private static string Run(string source)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var program = new JsParser(source).ParseProgram();
        new JsVm(runtime).Run(JsCompiler.Compile(program));
        return JsValue.ToStringValue(runtime.GetGlobal("result"));
    }
}
