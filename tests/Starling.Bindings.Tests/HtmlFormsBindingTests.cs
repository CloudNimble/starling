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

    // Each item is an option label, "*" for selected and "!" for disabled, or a group "[label! items...]".
    private const string BuildSelect = """
        function itemsOf(spec) { return spec.split(' ').filter(function (s) { return s.length; }); }
        function sig(s) {
          var out = [];
          for (var i = 0; i < s.options.length; i++) { if (s.options[i].selected) { out.push(i); } }
          return out.join('+') || '-';
        }
        function html(items) {
          var out = '', open = false;
          items.forEach(function (it) {
            if (it[0] === '[') { out += '<optgroup label=g' + (it.indexOf('!') > 0 ? ' disabled' : '') + '>'; open = true; return; }
            if (it === ']') { out += '</optgroup>'; open = false; return; }
            out += '<option' + (it.indexOf('*') > 0 ? ' selected' : '') + (it.indexOf('!') > 0 ? ' disabled' : '') + '>' + it[0] + '</option>';
          });
          return out;
        }
        function option(it) {
          var o = document.createElement('option');
          o.textContent = it[0];
          if (it.indexOf('*') > 0) { o.setAttribute('selected', ''); }
          if (it.indexOf('!') > 0) { o.setAttribute('disabled', ''); }
          return o;
        }
        function byDom(attrs, items, add) {
          var s = document.createElement('select');
          attrs.forEach(function (a) { s.setAttribute(a[0], a[1]); });
          document.body.appendChild(s);
          var parent = s, group = null;
          items.forEach(function (it) {
            if (it[0] === '[') {
              group = document.createElement('optgroup');
              group.label = 'g';
              if (it.indexOf('!') > 0) { group.disabled = true; }
              if (!add) { s.appendChild(group); parent = group; }
              return;
            }
            if (it === ']') { if (add) { s.add(group); } parent = s; group = null; return; }
            if (add && !group) { s.add(option(it)); } else { (group || parent).appendChild(option(it)); }
          });
          return s;
        }
        function byParser(attrs, items) {
          var a = attrs.map(function (x) { return x[0] + '="' + x[1] + '"'; }).join(' ');
          var d = new DOMParser().parseFromString('<!doctype html><select ' + a + '>' + html(items) + '</select>', 'text/html');
          return d.querySelector('select');
        }
        function byInnerHtmlFresh(attrs, items) {
          var s = document.createElement('select');
          attrs.forEach(function (a) { s.setAttribute(a[0], a[1]); });
          s.innerHTML = html(items);
          return s;
        }
        function all(attrs, spec) {
          var items = itemsOf(spec);
          return [sig(byParser(attrs, items)), sig(byInnerHtmlFresh(attrs, items)), sig(byDom(attrs, items, false)),
                  sig(byDom(attrs, items, true))].join(' ');
        }
        """;

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#selectedness-setting-algorithm", "4.10.7")]
    [SpecFact]
    [DataRow("", "a b c", "0")]
    [DataRow("", "a b* c* d", "2")]
    [DataRow("", "a! b! c", "2")]
    [DataRow("", "a! b!", "-")]
    [DataRow("size=3", "a b c", "-")]
    [DataRow("size=3", "a* b c*", "2")]
    [DataRow("multiple=", "a* b c*", "0+2")]
    [DataRow("", "[! a b ] c", "2")]
    [DataRow("", "a [ b* c ] d*", "3")]
    [DataRow("", "[ a b ] [ c* ] d", "2")]
    public void Every_way_of_building_a_select_selects_the_same_options(string attributes, string items, string expected)
    {
        var attrs = attributes.Length == 0 ? "[]" : "[['" + attributes.Split('=')[0] + "', '" + attributes.Split('=')[1] + "']]";
        Run(BuildSelect + $"result = all({attrs}, '{items}');").Should().Be(string.Join(' ', Enumerable.Repeat(expected, 4)));
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#selectedness-setting-algorithm", "4.10.7")]
    [SpecFact]
    public void Inserting_and_removing_options_runs_the_reset_after_each_change()
    {
        Run(BuildSelect + """
            var out = [];
            var s = byDom([], ['a']);
            var b = option('b*');
            s.insertBefore(b, s.firstChild);
            out.push(sig(s));
            s = byDom([], ['a', 'b*']);
            s.insertBefore(option('c*'), s.firstChild);
            out.push(sig(s));
            s = byDom([], ['a*', 'b']);
            s.appendChild(option('c*'));
            out.push(sig(s));
            s = byDom([], ['a', 'b*', 'c']);
            s.removeChild(s.options[1]);
            out.push(sig(s));
            s = byDom([], ['a!', 'b*', 'c']);
            s.removeChild(s.options[1]);
            out.push(sig(s));
            s = byDom([], ['a', '[', 'b*', ']', 'c']);
            s.removeChild(s.querySelector('optgroup'));
            out.push(sig(s));
            s = byDom([], ['a*', 'b', 'c']);
            s.appendChild(s.options[0]);
            out.push(sig(s));
            s = byDom([['multiple', '']], ['a*', 'b', 'c*']);
            s.removeAttribute('multiple');
            out.push(sig(s));
            s = document.createElement('select');
            s.options.length = 5;
            out.push(sig(s));
            s.selectedIndex = 3;
            s.options.length = 2;
            out.push(sig(s));
            s = byDom([], ['a!']);
            s.options[0].disabled = false;
            out.push(sig(s));
            s.appendChild(document.createTextNode(' '));
            out.push(sig(s));
            s.appendChild(option('b'));
            out.push(sig(s));
            s = byDom([], ['a', 'b']);
            s.options[1].selected = true;
            s.appendChild(s.options[1].cloneNode(true));
            out.push(sig(s));
            s = byDom([], ['a', 'b']);
            s.innerHTML = '<option>c<option selected>d<option>e';
            out.push(sig(s));
            s.innerHTML = '';
            s.appendChild(option('f!'));
            s.appendChild(option('g'));
            out.push(sig(s));
            result = out.join(' ');
            """).Should().Be("1 2 2 0 1 0 2 2 0 0 - - 0 2 1 1");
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

    [Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#dom-htmloptionscollection-length", "2.7.2.3")]
    [SpecFact]
    public void Options_length_above_100000_changes_nothing()
    {
        Run("""
            var s = document.createElement('select');
            s.add(new Option('A'));
            s.options.length = 2 ** 31;
            var a = s.length;
            s.length = 4294967295;
            var b = s.length;
            s.options.length = 100001;
            result = [a, b, s.length].join();
            """).Should().Be("1,1,1");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#the-form-element", "4.10.3")]
    [SpecFact]
    public void Form_control_named_submit_shadows_the_method_until_it_leaves()
    {
        Run("""
            document.body.innerHTML = '<form><input name=submit></form>';
            var f = document.forms[0];
            var shadowed = f.submit instanceof HTMLInputElement;
            f.firstChild.remove();
            result = [shadowed, typeof f.submit].join();
            """).Should().Be("true,function");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#the-form-element", "4.10.3")]
    [SpecFact]
    public void Repeated_reads_on_a_large_form_build_its_control_list_once()
    {
        var (runtime, _) = Env();
        Eval(runtime, """
            var html = '<form>';
            for (var i = 0; i < 5000; i++) { html += '<input name=c' + i + '>'; }
            document.body.innerHTML = html + '</form>';
            var form = document.forms[0];
            form.submit; form.elements;
            """);
        using var metrics = new SnapshotCounter();

        var result = Eval(runtime, """
            var hits = 0;
            for (var i = 0; i < 10000; i++) {
              if (typeof form.submit === 'function' && form.elements.length === 5000) { hits++; }
            }
            result = hits + ',' + (form.c4999 === form.elements[4999]);
            """);

        result.Should().Be("10000,true");
        metrics.Rebuilds.Should().BeLessThan(10);
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#dom-input-showpicker", "4.10.5.4")]
    [SpecFact]
    public void ShowPicker_requires_a_mutable_control_and_transient_activation()
    {
        var (runtime, _) = Env();
        Eval(runtime, """
            var i = document.createElement('input');
            var d = document.createElement('input');
            d.disabled = true;
            function name(f) { try { f(); return 'ok'; } catch (e) { return e.name; } }
            result = [name(function () { d.showPicker(); }), name(function () { i.showPicker(); })].join();
            """).Should().Be("InvalidStateError,NotAllowedError");

        WindowBinding.NotifyUserActivation(runtime, new Dom.Events.MouseEvent("mousedown"));

        Eval(runtime, "result = name(function () { i.showPicker(); });").Should().Be("ok");
    }

    private static string Run(string source)
    {
        var (runtime, _) = Env();
        return Eval(runtime, source);
    }

    private static (JsRuntime Runtime, Document Document) Env()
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

    private static string Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        new JsVm(runtime).Run(JsCompiler.Compile(program));
        return JsValue.ToStringValue(runtime.GetGlobal("result"));
    }

    // Counts rebuilds of a form's control list. Other tests running at the same time can add a
    // few, so callers assert an upper bound.
    private sealed class SnapshotCounter : IDisposable
    {
        private readonly System.Diagnostics.Metrics.MeterListener _listener = new();
        private long _rebuilds;

        public SnapshotCounter()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == Common.Diagnostics.StarlingTelemetry.SourceName
                    && instrument.Name == "dom.form_controls.snapshot")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<double>((_, _, _, _) => Interlocked.Increment(ref _rebuilds));
            _listener.Start();
        }

        public long Rebuilds => Interlocked.Read(ref _rebuilds);

        public void Dispose() => _listener.Dispose();
    }
}
