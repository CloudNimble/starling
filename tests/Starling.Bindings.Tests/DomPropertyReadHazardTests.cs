// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Bindings.Tests;

/// <summary>
/// Reads of inherited DOM attributes and methods at one call site that has
/// already run many times. Each test changes what the read must resolve to
/// and reads again at the same site.
/// </summary>
[TestClass]
public sealed class DomPropertyReadHazardTests
{
    private const string Setup = """
        function readId(e) { return e.id; }
        function readFirst(e) { return e.firstChild; }
        function callGet(e) { return e.getAttribute('id'); }
        function callHas(e) { return e.hasChildNodes(); }
        function make(id) {
            var e = document.createElement('div');
            e.id = id;
            e.appendChild(document.createElement('span'));
            return e;
        }
        function warm(e) {
            var s = '';
            for (var i = 0; i < 100; i++) { s = readId(e) + '|' + readFirst(e).localName + '|' + callGet(e) + '|' + callHas(e); }
            return s;
        }
        function show(e) {
            var first = readFirst(e);
            return readId(e) + '|' + (first && first.localName ? first.localName : String(first)) + '|' + callGet(e) + '|' + callHas(e);
        }
        """;

    [TestMethod]
    public void Warm_site_reads_each_element_its_own_values()
    {
        Eval("""
            var a = make('a'), b = make('b');
            b.removeChild(b.firstChild);
            warm(a);
            result = show(a) + ',' + show(b);
        """).Should().Be("a|span|a|true,b|null|b|false");
    }

    [TestMethod]
    public void Expando_on_the_instance_shadows_an_attribute_and_a_method()
    {
        Eval("""
            var a = make('a'), b = make('b');
            warm(a);
            Object.defineProperty(a, 'id', { value: 'own', configurable: true });
            Object.defineProperty(a, 'firstChild', { value: { localName: 'fake' }, configurable: true });
            a.getAttribute = function () { return 'mine'; };
            a.hasChildNodes = function () { return 'never'; };
            result = show(a) + ',' + show(b);
        """).Should().Be("own|fake|mine|never,b|span|b|true");
    }

    [TestMethod]
    public void Getter_redefined_on_Element_prototype_is_seen()
    {
        Eval("""
            var a = make('a');
            warm(a);
            var original = Object.getOwnPropertyDescriptor(Element.prototype, 'id');
            Object.defineProperty(Element.prototype, 'id', {
                get: function () { return 'patched:' + original.get.call(this); }, configurable: true
            });
            var patched = show(a);
            warm(a);
            Object.defineProperty(Element.prototype, 'id', original);
            result = patched + ',' + show(a);
        """).Should().Be("patched:a|span|a|true,a|span|a|true");
    }

    [TestMethod]
    public void Method_patched_on_Element_and_Node_prototypes_is_seen()
    {
        Eval("""
            var a = make('a');
            warm(a);
            var getAttribute = Element.prototype.getAttribute, hasChildNodes = Node.prototype.hasChildNodes;
            Element.prototype.getAttribute = function (name) { return 'patched:' + getAttribute.call(this, name); };
            Node.prototype.hasChildNodes = function () { return 'patched'; };
            var patched = show(a);
            warm(a);
            Element.prototype.getAttribute = getAttribute;
            Node.prototype.hasChildNodes = hasChildNodes;
            result = patched + ',' + show(a);
        """).Should().Be("a|span|patched:a|patched,a|span|a|true");
    }

    [TestMethod]
    public void Shadow_defined_on_an_intermediate_interface_prototype_is_seen()
    {
        Eval("""
            var a = make('a');
            warm(a);
            Object.defineProperty(HTMLElement.prototype, 'firstChild', {
                get: function () { return { localName: 'shadow' }; }, configurable: true
            });
            HTMLDivElement.prototype.hasChildNodes = function () { return 'div'; };
            var shadowed = show(a);
            warm(a);
            delete HTMLElement.prototype.firstChild;
            delete HTMLDivElement.prototype.hasChildNodes;
            result = shadowed + ',' + show(a);
        """).Should().Be("a|shadow|a|div,a|span|a|true");
    }

    [TestMethod]
    public void Receiver_moved_to_another_prototype_reads_that_chain()
    {
        Eval("""
            var a = make('a');
            warm(a);
            Object.setPrototypeOf(a, { id: 'other', firstChild: null, getAttribute: function () { return 'g'; }, hasChildNodes: function () { return 'h'; } });
            result = show(a);
        """).Should().Be("other|null|g|h");
    }

    [TestMethod]
    public void Dataset_attribute_shadows_an_inherited_property_read_at_a_warm_site()
    {
        Eval("""
            function readCtor(d) { return d.constructor; }
            var el = document.createElement('div'), d = el.dataset;
            var inherited = true;
            var ctor = Object.getPrototypeOf(d).constructor;
            for (var i = 0; i < 100; i++) { inherited = inherited && readCtor(d) === ctor; }
            el.setAttribute('data-constructor', 'attr');
            var shadowed = readCtor(d);
            el.removeAttribute('data-constructor');
            result = inherited + '|' + shadowed + '|' + (readCtor(d) === ctor);
        """).Should().Be("true|attr|true");
    }

    [TestMethod]
    public void Named_element_appears_on_the_document_at_a_site_that_read_undefined()
    {
        Eval("""
            function readFoo(o) { return o.foo; }
            var child = Object.create(document);
            var seen = '';
            for (var i = 0; i < 100; i++) { seen = String(readFoo(document)) + '|' + String(readFoo(child)); }
            var img = document.createElement('img');
            img.setAttribute('name', 'foo');
            document.body.appendChild(img);
            seen += '|' + (readFoo(document) === img) + '|' + (readFoo(child) === img);
            document.foo = 'expando';
            result = seen + '|' + readFoo(document) + '|' + readFoo(child);
        """).Should().Be("undefined|undefined|true|true|expando|expando");
    }

    [TestMethod]
    public void Document_method_read_at_a_warm_site_ignores_a_named_element_of_the_same_name()
    {
        Eval("""
            function readCreate(d) { return d.createElement; }
            var create = Document.prototype.createElement, same = true;
            for (var i = 0; i < 100; i++) { same = same && readCreate(document) === create; }
            var img = document.createElement('img');
            img.setAttribute('name', 'createElement');
            document.body.appendChild(img);
            result = same + '|' + (readCreate(document) === create);
        """).Should().Be("true|true");
    }

    [TestMethod]
    public void Storage_key_appears_at_a_site_that_read_undefined_and_never_hides_a_method()
    {
        Eval("""
            function readKey(s) { return s.token; }
            function readGetItem(s) { return s.getItem; }
            var getItem = Storage.prototype.getItem, seen = '';
            for (var i = 0; i < 100; i++) { seen = String(readKey(localStorage)) + '|' + (readGetItem(localStorage) === getItem); }
            localStorage.setItem('token', 'abc');
            localStorage.setItem('getItem', 'key');
            result = seen + '|' + readKey(localStorage) + '|' + (readGetItem(localStorage) === getItem);
        """).Should().Be("undefined|true|abc|true");
    }

    [TestMethod]
    public void Collection_index_shadows_an_inherited_index_property_read_at_a_warm_site()
    {
        Eval("""
            function first(c) { var { 0: item } = c; return item; }
            var parent = document.createElement('div'), children = parent.children;
            Object.prototype[0] = 'inherited';
            var seen = '';
            for (var i = 0; i < 100; i++) { seen = first(children); }
            parent.appendChild(document.createElement('span'));
            seen += '|' + first(children).localName;
            delete Object.prototype[0];
            result = seen;
        """).Should().Be("inherited|span");
    }

    [TestMethod]
    public void Form_control_appears_at_a_site_that_read_undefined()
    {
        Eval("""
            function readQ(f) { return f.q; }
            var form = document.createElement('form'), seen = '';
            document.body.appendChild(form);
            for (var i = 0; i < 100; i++) { seen = String(readQ(form)); }
            var input = document.createElement('input');
            input.name = 'q';
            form.appendChild(input);
            seen += '|' + (readQ(form) === input);
            form.removeChild(input);
            result = seen + '|' + readQ(form);
        """).Should().Be("undefined|true|undefined");
    }

    [TestMethod]
    public void Form_control_shadows_an_inherited_attribute_and_method_read_at_a_warm_site()
    {
        Eval("""
            function readTitle(f) { return f.title; }
            function readSubmit(f) { return f.submit; }
            var form = document.createElement('form'), other = document.createElement('form');
            document.body.appendChild(form);
            form.title = 't'; other.title = 'o';
            var submit = HTMLFormElement.prototype.submit, seen = '';
            for (var i = 0; i < 100; i++) { seen = readTitle(form) + '|' + (readSubmit(form) === submit); }
            var a = document.createElement('input'), b = document.createElement('input');
            a.name = 'title'; b.name = 'submit';
            form.appendChild(a); form.appendChild(b);
            seen += '|' + (readTitle(form) === a) + '|' + (readSubmit(form) === b);
            seen += '|' + readTitle(other) + '|' + (readSubmit(other) === submit);
            form.removeChild(a); form.removeChild(b);
            result = seen + '|' + readTitle(form) + '|' + (readSubmit(form) === submit);
        """).Should().Be("t|true|true|true|o|true|t|true");
    }

    [TestMethod]
    public void Form_control_added_inside_a_hot_loop_shadows_an_inherited_attribute()
    {
        Eval("""
            var form = document.createElement('form'), input = document.createElement('input');
            document.body.appendChild(form);
            form.title = 't';
            input.name = 'title';
            var strings = 0, controls = 0;
            for (var i = 0; i < 6000; i++) {
                if (i === 3000) { form.appendChild(input); }
                var v = form.title;
                if (v === 't') { strings++; } else if (v === input) { controls++; }
            }
            result = strings + '|' + controls;
        """).Should().Be("3000|3000");
    }

    [TestMethod]
    public void Dataset_attribute_added_inside_a_hot_loop_shadows_an_inherited_property()
    {
        Eval("""
            var el = document.createElement('div'), d = el.dataset;
            var ctor = Object.getPrototypeOf(d).constructor;
            var inherited = 0, attrs = 0;
            for (var i = 0; i < 6000; i++) {
                if (i === 3000) { el.setAttribute('data-constructor', 'attr'); }
                var v = d.constructor;
                if (v === ctor) { inherited++; } else if (v === 'attr') { attrs++; }
            }
            result = inherited + '|' + attrs;
        """).Should().Be("3000|3000");
    }

    [TestMethod]
    public void Storage_write_at_a_site_that_added_the_property_to_plain_objects_stores_the_key()
    {
        Eval("""
            function setToken(s, v) { s.token = v; }
            for (var i = 0; i < 100; i++) { setToken(Object.create(Storage.prototype), 'plain'); }
            setToken(localStorage, 'abc');
            result = localStorage.getItem('token') + '|' + localStorage.length;
        """).Should().Be("abc|1");
    }

    [TestMethod]
    public void Storage_write_inside_a_hot_loop_that_added_the_property_to_plain_objects_stores_the_key()
    {
        Eval("""
            var proto = Storage.prototype, target;
            for (var i = 0; i < 6000; i++) {
                target = i === 5999 ? localStorage : Object.create(proto);
                target.token = 'v' + i;
            }
            result = localStorage.getItem('token') + '|' + localStorage.length;
        """).Should().Be("v5999|1");
    }

    private static string Eval(string source)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var chunk = JsCompiler.Compile(new JsParser(Setup + source).ParseProgram());
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result").AsString;
    }
}
