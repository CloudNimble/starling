using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Bindings.Tests;

/// <summary>
/// B5-4 — MutationObserver tests. Covers the JS surface (constructable /
/// observable / disconnectable) and end-to-end record delivery now that the
/// DOM mutation hooks are wired: attribute/childList/characterData records are
/// queued from real DOM mutations and delivered on a drained microtask.
/// </summary>
[TestClass]
public sealed class MutationObserverTests
{
    [SpecFact]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyledeclaration-setproperty", "6.7")]
    public void Style_declarations_that_change_nothing_queue_no_record()
    {
        using var page = new SessionPage();
        page.Run("""
            var element = document.createElement('p');
            element.style.color = 'red';
            var records = [];
            new MutationObserver(function (list) {
                list.forEach(function (r) { records.push(r.oldValue); });
                log(records.join('|'));
            }).observe(element, { attributes: true, attributeOldValue: true });
            element.style.color = 'red';
            element.style.removeProperty('width');
            element.style.cssText = element.style.cssText;
            """);
        page.PumpUntilIdle();

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("color: red");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-element-attributes-change", "4.9")]
    public void Setting_an_attribute_to_its_value_queues_a_record_and_a_reaction()
    {
        using var page = new SessionPage();
        page.Run("""
            var calls = [];
            customElements.define('x-same', class extends HTMLElement {
                static observedAttributes = ['a'];
                attributeChangedCallback(name, oldValue, newValue) { calls.push(oldValue + '>' + newValue); }
            });
            var element = document.createElement('x-same');
            element.setAttribute('a', 'v');
            var records = [];
            new MutationObserver(function (list) {
                list.forEach(function (r) { records.push(r.attributeName + ':' + r.oldValue); });
                log(records.join());
                log(calls.join());
            }).observe(element, { attributes: true, attributeOldValue: true });
            element.setAttribute('a', 'v');
            element.getAttributeNode('a').value = 'v';
            element.setAttributeNS(null, 'a', 'v');
            """);
        page.PumpUntilIdle();

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("a:v,a:v,a:v", "null>v,v>v,v>v,v>v");
    }

    [TestMethod]
    public void Constructor_is_installed_globally_with_correct_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, "result = typeof MutationObserver;")
            .AsString.Should().Be("function");
        Eval(runtime, "result = MutationObserver.name;")
            .AsString.Should().Be("MutationObserver");
    }

    [TestMethod]
    public void Constructor_requires_callable_argument()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            try { new MutationObserver(); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");

        Eval(runtime, """
            try { new MutationObserver(123); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Constructor_accepts_callback_and_instance_has_correct_constructor_name()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            result = o.constructor.name;
        """).AsString.Should().Be("MutationObserver");
    }

    [TestMethod]
    public void Observe_with_empty_options_throws_type_error()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            try { o.observe(document.body, {}); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Observe_with_child_list_true_succeeds()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            o.observe(document.body, { childList: true });
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Observe_with_attribute_filter_validates_array()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            o.observe(document.body, { attributes: true, attributeFilter: ['class', 'id'] });
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Observe_requires_node_target()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            try { o.observe({}, { childList: true }); result = 'no-throw'; }
            catch (e) { result = (e && e.constructor && e.constructor.name) || 'other'; }
        """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    public void Disconnect_is_callable_and_idempotent()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            o.observe(document.body, { childList: true });
            o.disconnect();
            o.disconnect();
            result = 'ok';
        """).AsString.Should().Be("ok");
    }

    [TestMethod]
    public void Take_records_returns_array_and_is_empty_on_fresh_observer()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            var o = new MutationObserver(function () {});
            var r = o.takeRecords();
            result = Array.isArray(r) && r.length === 0 ? 'ok' : 'fail';
        """).AsString.Should().Be("ok");
    }

    // -------------------- end-to-end record delivery -----------------------

    [TestMethod]
    public void Attribute_records_carry_old_value_on_set_replace_and_remove()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            var o = new MutationObserver(function (records) {
                for (var i = 0; i < records.length; i++) {
                    var r = records[i];
                    recs.push(r.type + ':' + r.attributeName + ':' + r.oldValue);
                }
            });
            o.observe(document.body, { attributes: true, attributeOldValue: true });
            document.body.setAttribute('data-x', 'one');  // add    -> oldValue null
            document.body.setAttribute('data-x', 'two');  // replace-> oldValue "one"
            document.body.removeAttribute('data-x');       // remove -> oldValue "two"
        """);
        runtime.DrainMicrotasks();
        // The removal record (last) must carry "two" — the bug under review left
        // oldValue null on the remove path.
        Eval(runtime, "result = recs.join('|');").AsString
            .Should().Be("attributes:data-x:null|attributes:data-x:one|attributes:data-x:two");
    }

    [TestMethod]
    public void ChildList_records_fire_for_append_and_remove()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            var o = new MutationObserver(function (records) {
                for (var i = 0; i < records.length; i++) {
                    var r = records[i];
                    recs.push(r.type + ':+' + r.addedNodes.length + ':-' + r.removedNodes.length);
                }
            });
            o.observe(document.body, { childList: true });
            var d = document.createElement('div');
            document.body.appendChild(d);
            document.body.removeChild(d);
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = recs.join('|');").AsString
            .Should().Be("childList:+1:-0|childList:+0:-1");
    }

    [TestMethod]
    public void ChildList_fragment_insert_produces_one_record_with_all_added_nodes()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            var o = new MutationObserver(function (records) {
                for (var i = 0; i < records.length; i++)
                    recs.push(records[i].type + ':+' + records[i].addedNodes.length);
            });
            o.observe(document.body, { childList: true });
            var frag = document.createDocumentFragment();
            frag.appendChild(document.createElement('a'));
            frag.appendChild(document.createElement('b'));
            document.body.appendChild(frag);
        """);
        runtime.DrainMicrotasks();
        // One record covering both moved nodes — not two single-node records.
        Eval(runtime, "result = recs.join('|');").AsString.Should().Be("childList:+2");
    }

    [TestMethod]
    public void CharacterData_record_carries_old_value()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            var t = document.createTextNode('abc');
            document.body.appendChild(t);
            var o = new MutationObserver(function (records) {
                for (var i = 0; i < records.length; i++)
                    recs.push(records[i].type + ':' + records[i].oldValue);
            });
            o.observe(t, { characterData: true, characterDataOldValue: true });
            t.data = 'xyz';
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = recs.join('|');").AsString
            .Should().Be("characterData:abc");
    }

    [TestMethod]
    public void Observing_same_target_twice_does_not_duplicate_records()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.count = 0;
            var o = new MutationObserver(function (records) { count += records.length; });
            o.observe(document.body, { attributes: true });
            o.observe(document.body, { attributes: true }); // re-observe same target
            document.body.setAttribute('data-y', '1');
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = count;").AsNumber.Should().Be(1);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-mutationobserver-observe", "4.3.1")]
    public void Observe_implies_attributes_from_attributeFilter_or_attributeOldValue()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            function watch(label, options) {
                new MutationObserver(function (records) {
                    for (var i = 0; i < records.length; i++) {
                        recs.push(label + ':' + records[i].attributeName + ':' + records[i].oldValue);
                    }
                }).observe(document.body, options);
            }
            watch('filter', { attributeFilter: ['class'] });
            watch('old', { attributeOldValue: true });
            watch('plain', { attributeOldValue: false });
            watch('undefined', { attributes: undefined, attributeFilter: ['id'] });
            document.body.setAttribute('class', 'a');
            document.body.setAttribute('id', 'b');
            document.body.setAttribute('class', 'c');
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = recs.join('|');").AsString.Should().Be(
            "filter:class:null|filter:class:null"
            + "|old:class:null|old:id:null|old:class:a"
            + "|plain:class:null|plain:id:null|plain:class:null"
            + "|undefined:id:null");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-mutationobserver-observe", "4.3.1")]
    public void Observe_implies_characterData_from_characterDataOldValue()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            globalThis.recs = [];
            var text = document.createTextNode('abc');
            document.body.appendChild(text);
            new MutationObserver(function (records) {
                for (var i = 0; i < records.length; i++) {
                    recs.push(records[i].type + ':' + records[i].oldValue);
                }
            }).observe(text, { characterDataOldValue: true });
            text.data = 'xyz';
        """);
        runtime.DrainMicrotasks();
        Eval(runtime, "result = recs.join('|');").AsString.Should().Be("characterData:abc");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-mutationobserver-observe", "4.3.1")]
    public void Observe_rejects_options_that_contradict_each_other()
    {
        var (runtime, _) = BuildEnv();
        Eval(runtime, """
            function outcome(options) {
                try {
                    new MutationObserver(function () {}).observe(document.body, options);
                    return 'ok';
                } catch (e) {
                    return e.constructor.name;
                }
            }
            result = [
                outcome({ childList: true, attributes: false, attributeOldValue: true }),
                outcome({ childList: true, attributes: false, attributeFilter: ['id'] }),
                outcome({ childList: true, characterData: false, characterDataOldValue: true }),
                outcome({ attributes: false, attributeFilter: ['id'] }),
                outcome({ attributes: undefined, attributeOldValue: undefined, attributeFilter: undefined }),
                outcome({ childList: true, attributeFilter: null }),
                outcome({ childList: true, attributes: false, attributeOldValue: false }),
                outcome({ childList: true, characterData: false, characterDataOldValue: false })
            ].join();
        """).AsString.Should().Be("TypeError,TypeError,TypeError,TypeError,TypeError,TypeError,ok,ok");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#invoke-a-callback-function", "Report callback exceptions in their realm")]
    public void Foreign_callback_receives_its_observer_and_reports_in_its_own_realm()
    {
        var (runtime, _) = BuildEnv();
        var (foreign, _) = BuildEnv();
        List<string> reports = [];
        foreign.Realm.ConsoleSink = (_, message) => reports.Add(message);
        runtime.Global.Set("foreignCallback", Eval(foreign, """
            result = function(records, observer) {
                globalThis.matched = this === observer && observer === globalThis.expected;
                globalThis.localArray = records instanceof Array && records.length === 1;
                throw 'callback-marker';
            };
        """));
        foreign.Global.Set("expected", Eval(runtime, """
            var observer = new MutationObserver(foreignCallback);
            observer.observe(document.body, { attributes: true });
            result = observer;
        """));
        Eval(runtime, "document.body.setAttribute('title', 'changed');");
        runtime.DrainMicrotasks();
        using var scope = new AwesomeAssertions.Execution.AssertionScope();
        foreign.GetGlobal("matched").AsBool.Should().BeTrue();
        reports.Should().ContainSingle(message => message.Contains("callback-marker", StringComparison.Ordinal));
        foreign.GetGlobal("localArray").AsBool.Should().BeTrue();
    }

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

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
