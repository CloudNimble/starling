using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
namespace Starling.Bindings.Tests;

[TestClass]
public sealed class StorageTests
{
    private readonly Js.Hosting.WebStorage _localStorage = new();

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#legacy-platform-object-defineownproperty")]
    public void Storage_distinguishes_generic_and_data_descriptors()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            var s = localStorage;
            var generic = Reflect.defineProperty(s, 'generic', {enumerable: false});
            Object.defineProperty(s, 'u', {value: undefined});
            var writable = Reflect.defineProperty(s, 'w', {writable: false});
            var sym = Symbol(); Object.defineProperty(s, sym, {value: 4, configurable: true});
            Object.defineProperty(s, sym, {enumerable: true});
            result = [generic, s.getItem('generic') === null, s.u === 'undefined', writable, s.w === 'undefined',
                s[sym], Object.getOwnPropertyDescriptor(s, sym).writable].join(':');
            """).AsString.Should().Be("false:true:true:true:true:4:false");
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#legacy-platform-object")]
    public void Named_storage_definitions_and_deletion_use_host_state()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            var s = localStorage, sym = Symbol('s'); s[sym] = 3;
            var defined = Reflect.defineProperty(s, 'a', {value: {toString() { return 'stored'; }}});
            s.setItem('getItem', 'hidden'); s['02'] = 2; s['1'] = 1;
            result = [defined, s.getItem('a'), Object.hasOwn(s, 'getItem'), typeof s.getItem,
                Object.keys(s), Reflect.ownKeys(s).pop() === sym, Reflect.deleteProperty(s, 'a'),
                s.getItem('a') === null, Reflect.defineProperty(s, 'bad', {get() { return 1; }})].join(':');
            """).AsString.Should().Be("true:stored:false:function:a,02,1:true:true:true:false");
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object")]
    public void Storage_has_an_interface_prototype_and_an_illegal_constructor()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            var error;
            try { new Storage(); } catch (e) { error = e.name; }
            result = [typeof Storage, localStorage instanceof Storage, sessionStorage instanceof Storage,
                Object.getPrototypeOf(localStorage) === Storage.prototype,
                Object.prototype.toString.call(localStorage), error].join(':');
            """).AsString.Should().Be("function:true:true:true:[object Storage]:TypeError");
    }

    [TestMethod]
    [DataRow("key", "0")]
    [DataRow("getItem", "'k'")]
    [DataRow("setItem", "'k', 'v'")]
    [DataRow("removeItem", "'k'")]
    [DataRow("clear", "")]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations")]
    public void Operations_check_the_receiver(string method, string arguments)
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, $$"""
            var error = 'none';
            try { localStorage.{{method}}.call({}, {{arguments}}); } catch (e) { error = e.name; }
            result = error;
            """).AsString.Should().Be("TypeError");
    }

    [TestMethod]
    [DataRow("key()")]
    [DataRow("getItem()")]
    [DataRow("setItem('k')")]
    [DataRow("removeItem()")]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations")]
    public void Operations_require_their_idl_arguments(string operation)
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, $$"""
            var error = 'none';
            try { localStorage.{{operation}}; } catch (e) { error = e.name; }
            result = error + ':' + localStorage.length;
            """).AsString.Should().Be("TypeError:0");
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-DOMString")]
    public void String_conversion_runs_script_and_propagates_its_exception_before_writing()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            var sentinel = {}, caught;
            localStorage.setItem({ toString() { return 'first'; } }, { toString() { return 'value'; } });
            try { localStorage.setItem('first', { toString() { throw sentinel; } }); } catch (e) { caught = e; }
            result = [localStorage.getItem('first'), localStorage.length, caught === sentinel].join(':');
            """).AsString.Should().Be("value:1:true");
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-unsigned-long")]
    public void Key_converts_to_an_unsigned_long()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            localStorage.setItem('first', '1'); localStorage.setItem('second', '2');
            result = [localStorage.key(4294967297), localStorage.key({ valueOf() { return 1; } }),
                localStorage.key(-1), localStorage.key(Infinity)].join(':');
            """).AsString.Should().Be("second:second::first");
    }

    [TestMethod]
    public void SetItem_then_getItem_round_trips()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, "localStorage.setItem('k', 'v'); result = localStorage.getItem('k');")
            .AsString.Should().Be("v");
    }

    [TestMethod]
    public void Bracket_access_is_named_setter()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, "localStorage.foo = 'bar'; result = localStorage.getItem('foo');")
            .AsString.Should().Be("bar");
        Eval(runtime, "result = localStorage.foo;").AsString.Should().Be("bar");
    }

    [TestMethod]
    public void Missing_key_returns_null_from_getItem_but_undefined_from_bracket()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, "result = localStorage.getItem('absent');").IsNull.Should().BeTrue();
        Eval(runtime, "result = typeof localStorage.absent;").AsString.Should().Be("undefined");
    }

    [TestMethod]
    public void Length_reflects_count()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, "localStorage.setItem('a', '1'); localStorage.setItem('b', '2'); result = localStorage.length;")
            .AsNumber.Should().Be(2);
    }

    [TestMethod]
    public void Key_returns_insertion_ordered_entry()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            localStorage.setItem('first', '1');
            localStorage.setItem('second', '2');
            result = localStorage.key(0) + '/' + localStorage.key(1);
        """).AsString.Should().Be("first/second");
    }

    [TestMethod]
    public void RemoveItem_and_clear_drop_entries()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            localStorage.setItem('a', '1');
            localStorage.setItem('b', '2');
            localStorage.removeItem('a');
            var afterRemove = localStorage.length;
            localStorage.clear();
            result = afterRemove + ':' + localStorage.length;
        """).AsString.Should().Be("1:0");
    }

    [TestMethod]
    public void Values_are_coerced_to_strings()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, "localStorage.setItem('n', 42); result = localStorage.getItem('n');")
            .AsString.Should().Be("42");
        Eval(runtime, "localStorage.b = true; result = localStorage.getItem('b');")
            .AsString.Should().Be("true");
    }

    [TestMethod]
    public void LocalStorage_is_shared_across_same_origin_realms()
    {
        var first = BuildEnv("https://a.example.com/page1");
        Eval(first, "localStorage.setItem('shared', 'yes');");

        var second = BuildEnv("https://a.example.com/page2");
        Eval(second, "result = localStorage.getItem('shared');")
            .AsString.Should().Be("yes");
    }

    [TestMethod]
    public void LocalStorage_is_isolated_across_origins()
    {
        var first = BuildEnv("https://a.example.com/");
        Eval(first, "localStorage.setItem('only-a', '1');");

        var second = BuildEnv("https://b.example.com/");
        Eval(second, "result = localStorage.getItem('only-a');")
            .IsNull.Should().BeTrue();
    }

    [TestMethod]
    public void SessionStorage_is_isolated_across_realms()
    {
        var first = BuildEnv("https://a.example.com/");
        Eval(first, "sessionStorage.setItem('s', 'one');");

        var second = BuildEnv("https://a.example.com/");
        Eval(second, "result = sessionStorage.getItem('s');")
            .IsNull.Should().BeTrue();
    }

    // (Direct `delete localStorage.foo` is covered by removeItem above; the JS
    // compiler does not yet emit the `delete` unary opcode — pin a test when
    // that compiler gap closes.)

    [TestMethod]
    public void Object_keys_returns_insertion_ordered_entries()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            localStorage.setItem('one', '1');
            localStorage.setItem('two', '2');
            result = Object.keys(localStorage).join(',');
        """).AsString.Should().Be("one,two");
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#named-property-visibility")]
    public void For_in_visits_visible_keys_before_shadowing_interface_members()
    {
        var runtime = BuildEnv("https://a.example.com/");
        Eval(runtime, """
            localStorage.setItem('length', 'x');
            localStorage.setItem('k', 'v');
            var seen = [];
            for (var key in localStorage) {
                if (key === 'length' || key === 'k') seen.push(key);
            }
            result = [seen.join(','), 'length' in localStorage, Object.hasOwn(localStorage, 'length'),
                Object.getOwnPropertyDescriptor(localStorage, 'length') === undefined, localStorage.length].join(':');
        """).AsString.Should().Be("k,length:true:false:true:2");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    [DataRow("file:///a/one.html", "file:///b/two.html")]
    [DataRow("data:text/html,one", "data:text/html,two")]
    [DataRow("file:///a/one.html", "data:text/html,two")]
    public void Opaque_origin_pages_do_not_share_local_storage(string first, string second)
    {
        Eval(BuildEnv(first), "localStorage.setItem('k', 'secret'); result = localStorage.getItem('k');").AsString.Should().Be("secret");

        Eval(BuildEnv(second), "result = String(localStorage.getItem('k'));").AsString.Should().Be("null");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    public void A_file_page_keeps_local_storage_across_a_reload()
    {
        Eval(BuildEnv("file:///a/one.html"), "localStorage.setItem('k', 'kept'); result = 0;");

        Eval(BuildEnv("file:///a/one.html?again#top"), "result = String(localStorage.getItem('k'));").AsString.Should().Be("kept");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    public void A_data_page_does_not_keep_local_storage_across_a_reload()
    {
        Eval(BuildEnv("data:text/html,one"), "localStorage.setItem('k', 'gone'); result = 0;");

        Eval(BuildEnv("data:text/html,one"), "result = String(localStorage.getItem('k'));").AsString.Should().Be("null");
    }

    [Starling.Spec.SpecFact]
    [Starling.Spec.Spec("storage", "https://storage.spec.whatwg.org/#obtain-a-storage-key", "obtain a storage key")]
    public void Tuple_origin_pages_share_local_storage()
    {
        Eval(BuildEnv("https://a.example.com/one"), "localStorage.setItem('k', 'shared'); result = 0;");

        Eval(BuildEnv("https://a.example.com/two"), "result = String(localStorage.getItem('k'));").AsString.Should().Be("shared");
    }

    private JsRuntime BuildEnv(string url)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        var history = new Js.Hosting.SessionHistory(Js.Hosting.SessionHistory.DefaultMaxEntries);
        history.Navigate(url, new Starling.Js.Hosting.DocumentRequest.Host());
        WindowBinding.Install(runtime, doc, new Js.Hosting.WindowState(_localStorage, new(), new(), new(), history,
            new(new Js.Hosting.IndexedDb.InMemoryIndexedDbStore()), new(), Js.Hosting.NavigationTiming.StartNow(Js.Hosting.NavigationTimingType.Navigate)));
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
