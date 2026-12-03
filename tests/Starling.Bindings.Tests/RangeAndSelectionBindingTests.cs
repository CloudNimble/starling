// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// The script view of AbstractRange, StaticRange, Range and Selection. The
/// range and selection algorithms have their own tests in Starling.Dom.Tests.
/// </summary>
[TestClass]
public sealed class RangeAndSelectionBindingTests
{
    private const string StaticRangeOnBody =
        "new StaticRange({ startContainer: document.body, startOffset: 0, endContainer: document.body, endOffset: 0 })";

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-abstractrange", "5.3")]
    public void AbstractRange_is_the_parent_of_Range_and_StaticRange()
    {
        Eval($$"""
            var has = Object.prototype.hasOwnProperty;
            var range = new Range();
            var fixed = {{StaticRangeOnBody}};
            result = [
                range instanceof AbstractRange,
                fixed instanceof AbstractRange,
                fixed instanceof Range,
                Object.getPrototypeOf(Range.prototype) === AbstractRange.prototype,
                has.call(AbstractRange.prototype, 'startContainer'),
                has.call(Range.prototype, 'startContainer'),
                fixed.startContainer === document.body,
                fixed.collapsed
            ].join();
        """).AsString.Should().Be("true,true,false,true,true,false,true,true");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-staticrange-staticrange", "5.4")]
    public void StaticRange_constructor_rejects_a_doctype_boundary_and_a_missing_member()
    {
        Eval("""
            var doctype = document.implementation.createDocumentType('html', '', '');
            var names = [];
            try {
                new StaticRange({ startContainer: doctype, startOffset: 0, endContainer: document.body, endOffset: 0 });
            } catch (e) { names.push(e.name); }
            try {
                new StaticRange({ startContainer: document.body, startOffset: 0, endContainer: document.body });
            } catch (e) { names.push(e.name); }
            var sentinel = {};
            try {
                new StaticRange({ get endContainer() { throw sentinel; } });
            } catch (e) { names.push(e === sentinel); }
            result = names.join();
        """).AsString.Should().Be("InvalidNodeTypeError,TypeError,true");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-interface-object", "3.7.1")]
    public void Interface_without_a_constructor_operation_cannot_be_constructed()
    {
        Eval("""
            var names = [];
            try { new AbstractRange(); } catch (e) { names.push(e.name); }
            try { new Selection(); } catch (e) { names.push(e.name); }
            result = names.join();
        """).AsString.Should().Be("TypeError,TypeError");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object")]
    public void Constructors_require_new_before_reading_arguments()
    {
        Eval("""
            var errors = [], reads = 0;
            try { Range(); } catch (e) { errors.push(e instanceof TypeError); }
            try { Range.call(Range); } catch (e) { errors.push(e instanceof TypeError); }
            try { StaticRange({ get endContainer() { reads++; return document.body; } }); }
            catch (e) { errors.push(e instanceof TypeError); }
            result = [errors.join(','), reads, new Range() instanceof Range].join(':');
        """).AsString.Should().Be("true,true,true:0:true");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#internally-create-a-new-object-implementing-the-interface")]
    public void Generated_constructors_use_new_target_prototypes_and_preserve_host_identity()
    {
        Eval("""
            class CustomRange extends Range {}
            var range = new CustomRange();
            range.selectNodeContents(document.body);
            getSelection().addRange(range);
            var prototype = Object.create(Range.prototype), reads = 0;
            var target = new Proxy(function () {}, {
                get(object, key) {
                    if (key === 'prototype') { reads++; return prototype; }
                    return Reflect.get(object, key);
                }
            });
            var other = Reflect.construct(Range, [], target);
            result = [Object.getPrototypeOf(range) === CustomRange.prototype,
                getSelection().getRangeAt(0) === range, Object.getPrototypeOf(other) === prototype,
                other.startContainer === document, reads].join(':');
        """).AsString.Should().Be("true:true:true:true:1");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object")]
    public void Constructor_converts_arguments_then_reads_prototype_before_running_implementation()
    {
        Eval("""
            var log = [], sentinel = {}, caught;
            var doctype = document.implementation.createDocumentType('html', '', '');
            var init = {
                get endContainer() { log.push('endContainer'); return document.body; },
                get endOffset() { log.push('endOffset'); return 0; },
                get startContainer() { log.push('startContainer'); return doctype; },
                get startOffset() { log.push('startOffset'); return 0; }
            };
            var target = new Proxy(function () {}, {
                get(object, key) { if (key === 'prototype') { log.push('prototype'); throw sentinel; } }
            });
            try { Reflect.construct(StaticRange, [init], target); } catch (e) { caught = e; }
            result = [log.join(','), caught === sentinel].join(':');
        """).AsString.Should().Be("endContainer,endOffset,startContainer,startOffset,prototype:true");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#internally-create-a-new-object-implementing-the-interface")]
    public void Constructor_fallback_uses_new_targets_realm_without_reading_mutable_globals()
    {
        Eval("""
            var frame = document.createElement('iframe'); document.body.appendChild(frame);
            var child = frame.contentWindow, expected = child.Range.prototype;
            var target = child.Function(''); target.prototype = null;
            child.Range = function Replacement() {};
            var range = Reflect.construct(Range, [], target);
            var bound = Reflect.construct(Range, [], target.bind(null));
            var start = Object.getOwnPropertyDescriptor(AbstractRange.prototype, 'startContainer').get;
            var revoked = Proxy.revocable(target, {
                get() { revoked.revoke(); return null; }
            });
            var error;
            try { Reflect.construct(Range, [], revoked.proxy); } catch (e) { error = e; }
            var custom = Object.create(Range.prototype);
            var provided = Proxy.revocable(target, {
                get() { provided.revoke(); return custom; }
            });
            var explicit = Reflect.construct(Range, [], provided.proxy);
            result = [Object.getPrototypeOf(range) === expected,
                Object.getPrototypeOf(bound) === expected, start.call(range) === document,
                error instanceof TypeError && !(error instanceof child.TypeError),
                Object.getPrototypeOf(explicit) === custom].join(':');
        """).AsString.Should().Be("true:true:true:true:true");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#dfn-attribute-getter", "3.7.6")]
    public void Member_rejects_a_receiver_that_does_not_implement_its_interface()
    {
        Eval($$"""
            var names = [];
            var collapsed = Object.getOwnPropertyDescriptor(AbstractRange.prototype, 'collapsed').get;
            try { collapsed.call({}); } catch (e) { names.push(e.name); }
            try { Range.prototype.setStart.call({{StaticRangeOnBody}}, document.body, 0); } catch (e) { names.push(e.name); }
            try { Selection.prototype.toString.call(new Range()); } catch (e) { names.push(e.name); }
            result = names.join();
        """).AsString.Should().Be("TypeError,TypeError,TypeError");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-unsigned-long", "3.2.4.7")]
    public void Offsets_use_the_unsigned_long_conversion()
    {
        Eval("""
            var text = document.createTextNode('abcdef');
            document.body.appendChild(text);
            var selection = getSelection();
            selection.collapse(text, 4294967298);
            var wrapped = selection.focusOffset;
            selection.collapse(text, { valueOf: function () { return 3; } });
            result = [wrapped, selection.focusOffset].join();
        """).AsString.Should().Be("2,3");
    }

    [TestMethod]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#dfn-class-string", "3.7.3")]
    public void Platform_object_has_the_interface_name_as_its_class_string()
    {
        Eval($$"""
            var string = Object.prototype.toString;
            result = [string.call(new Range()), string.call(getSelection()),
                string.call({{StaticRangeOnBody}})].join();
        """).AsString.Should().Be("[object Range],[object Selection],[object StaticRange]");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-range-createcontextualfragment", "8.5.7")]
    public void CreateContextualFragment_parses_markup_in_the_context_of_the_start_node()
    {
        Eval("""
            var table = document.createElement('table');
            var tbody = document.createElement('tbody');
            table.appendChild(tbody);
            document.body.appendChild(table);
            var inTable = document.createRange();
            inTable.selectNodeContents(tbody);
            var rows = inTable.createContextualFragment('<tr><td>x</td></tr>');
            // The start node of a new Range is the document, so the context is a body element.
            var inBody = new Range().createContextualFragment('<tr><td>y</td></tr>');
            result = [
                rows.nodeType, rows.firstChild.localName, rows.firstChild.firstChild.localName,
                inBody.childNodes.length, inBody.firstChild.nodeType, inBody.textContent,
                tbody.childNodes.length
            ].join();
        """).AsString.Should().Be("11,tr,td,1,3,y,0");
    }

    [TestMethod]
    [Spec("selection-api", "https://w3c.github.io/selection-api/#dom-document-getselection", "5")]
    public void Selection_is_one_object_for_each_document_with_a_browsing_context()
    {
        Eval("""
            var range = document.createRange();
            range.selectNodeContents(document.body);
            var selection = getSelection();
            selection.addRange(range);
            result = [
                selection === document.getSelection(),
                selection.getRangeAt(0) === range,
                document.implementation.createHTMLDocument('').getSelection()
            ].join();
        """).AsString.Should().Be("true,true,");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-range-bp-set", "5.5")]
    public void Range_error_reaches_script_as_a_DOMException()
    {
        Eval("""
            try {
                document.createRange().setStart(document.body, 99);
                result = 'no error';
            } catch (e) {
                result = [e instanceof DOMException, e.name].join();
            }
        """).AsString.Should().Be("true,IndexSizeError");
    }

    private static JsValue Eval(string source)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
