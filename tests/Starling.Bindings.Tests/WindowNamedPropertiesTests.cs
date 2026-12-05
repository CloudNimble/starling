// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML "named access on the Window object" through the Web IDL named
/// properties object of Window.</summary>
[TestClass]
public sealed class WindowNamedPropertiesTests
{
    private const string NamedAccess = "https://html.spec.whatwg.org/multipage/nav-history-apis.html#named-access-on-the-window-object";
    private const string NamedAccessSection = "7.2.2.3 Named access on the Window object";
    private const string NamedPropertiesObject = "https://webidl.spec.whatwg.org/#named-properties-object";
    private const string NamedPropertiesObjectSection = "3.7.4 Named properties object";

    private static SessionPage PageWith(string bodyHtml)
    {
        var page = new SessionPage();
        page.Run("document.body.innerHTML = " + System.Text.Json.JsonSerializer.Serialize(bodyHtml) + ";");
        return page;
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void An_element_id_is_a_global_name()
    {
        using var page = PageWith("<div id=o></div><dialog id=d></dialog><div id=longer></div>");

        page.Run("""
            log([typeof o, typeof d, typeof longer, typeof window.longer].join());
            log(o === document.getElementById('o') && d.localName === 'dialog' && window.longer === longer);
            """);

        page.Log.Should().Equal("object,object,object,object", "true");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Several_elements_with_one_name_read_as_a_live_html_collection()
    {
        using var page = PageWith("<p id=x></p><img name=x><div name=x></div>");

        page.Run("""
            var c = window.x;
            log([Object.prototype.toString.call(c), c.length, c[0].localName, c[1].localName].join());
            document.body.appendChild(document.createElement('form')).name = 'x';
            log(c.length);
            """);

        page.Log.Should().Equal("[object HTMLCollection],2,p,img", "3");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Only_embed_form_img_and_object_are_named_by_their_name_attribute()
    {
        using var page = PageWith(
            "<embed name=e1><form name=f1></form><img name=i1><object name=o1></object><div name=d1></div><input name=n1><a name=a1></a>");

        page.Run("""
            log(['e1', 'f1', 'i1', 'o1', 'd1', 'n1', 'a1'].map(function (n) { return typeof window[n]; }).join());
            """);

        page.Log.Should().Equal("object,object,object,object,undefined,undefined,undefined");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void An_empty_id_and_a_non_html_element_are_not_named()
    {
        using var page = PageWith("<div id=''></div>");

        page.Run("""
            var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
            svg.id = 'svgId';
            document.body.appendChild(svg);
            log([typeof window[''], typeof window.svgId].join());
            """);

        page.Log.Should().Equal("undefined,undefined");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void Named_properties_never_hide_declarations_own_globals_or_prototype_members()
    {
        using var page = PageWith(
            "<div id=declared></div><div id=fn></div><div id=lexical></div><div id=document></div>"
            + "<div id=addEventListener></div><div id=toString></div><div id=postMessage></div><div id=hasOwnProperty></div>");

        page.Run("""
            var declared = 1;
            function fn() { return 2; }
            let lexical = 3;
            log([declared, fn(), lexical].join());
            log([document.nodeType, typeof addEventListener, typeof toString, typeof postMessage, typeof hasOwnProperty].join());
            log([window.declared, typeof window.fn, window.lexical.localName].join());
            """);

        page.Log.Should().Equal("1,2,3", "9,function,function,function,function", "1,function,div");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void A_hoisted_var_hides_a_named_property_before_its_assignment()
    {
        using var page = PageWith("<div id=bare></div><div id=App></div>");

        page.Run("""
            log(typeof bare);
            var bare;
            var App = App || {};
            log(Object.prototype.toString.call(App));
            """);

        page.Log.Should().Equal("undefined", "[object Object]");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Assigning_a_named_global_creates_an_own_property_that_wins()
    {
        using var page = PageWith("<div id=o></div><div id=p></div>");

        page.Run("""
            o = 1;
            window.p = 2;
            log([o, window.o, p, Object.getOwnPropertyDescriptor(window, 'o').value].join());
            delete window.o;
            log(typeof o);
            """);

        page.Log.Should().Equal("1,1,2,1", "object");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_named_property_follows_the_document_tree()
    {
        using var page = PageWith("<div id=o></div>");

        page.Run("""
            var el = document.getElementById('o');
            var seen = [typeof o];
            el.remove();
            seen.push(typeof o);
            document.body.appendChild(el);
            seen.push(typeof o);
            el.id = 'renamed';
            seen.push(typeof o, renamed === el);
            el.removeAttribute('id');
            seen.push(typeof renamed);
            el.setAttribute('id', 'back');
            seen.push(back === el);
            log(seen.join());
            """);

        page.Log.Should().Equal("object,undefined,object,undefined,true,undefined,true");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void A_named_property_is_inherited_and_not_an_own_property_of_window()
    {
        using var page = PageWith("<div id=o></div>");

        page.Run("""
            var named = Object.getPrototypeOf(Window.prototype);
            var d = Object.getOwnPropertyDescriptor(named, 'o');
            log(['o' in window, Object.getOwnPropertyNames(window).indexOf('o'), window.hasOwnProperty('o'),
                 Object.getOwnPropertyDescriptor(window, 'o') === undefined].join());
            log([d.value === o, d.writable, d.enumerable, d.configurable, Object.keys(window).indexOf('o')].join());
            log([named[Symbol.toStringTag], Object.getOwnPropertyNames(named).length].join());
            """);

        page.Log.Should().Equal("true,-1,false,true", "true,true,false,true,-1", "WindowProperties,0");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void The_named_properties_object_rejects_define_delete_extension_and_prototype_changes()
    {
        using var page = PageWith("<div id=o></div>");

        page.Run("""
            var named = Object.getPrototypeOf(Window.prototype);
            function err(f) { try { return String(f()); } catch (e) { return e.name; } }
            log([
              err(function () { Object.defineProperty(named, 'x', { value: 1 }); }),
              Reflect.defineProperty(named, 'o', { value: 1 }),
              Reflect.deleteProperty(named, 'o'),
              Reflect.deleteProperty(named, 'missing'),
              err(function () { 'use strict'; delete named.o; }),
              Reflect.setPrototypeOf(named, null),
              Reflect.setPrototypeOf(named, EventTarget.prototype),
              err(function () { Object.setPrototypeOf(named, {}); }),
              Reflect.preventExtensions(named),
              Object.isExtensible(named),
              typeof o,
            ].join());
            """);

        page.Log.Should().Equal("TypeError,false,false,false,TypeError,false,true,TypeError,false,true,object");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void An_unmatched_name_stays_unresolvable()
    {
        // A page session reads unresolved globals leniently; a bare window realm keeps the
        // ECMAScript ReferenceError.
        var document = new Document();
        var html = document.AppendChild(document.CreateElement("html"));
        var body = html.AppendChild(document.CreateElement("body"));
        var named = (Element)body.AppendChild(document.CreateElement("div"));
        named.Id = "o";
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, document, Js.Hosting.WindowState.Create("about:blank"));

        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser("""
            var r;
            try { missingName; r = 'resolved'; } catch (e) { r = e.name; }
            result = [typeof missingName, r, 'missingName' in window, typeof o].join();
            """).ParseProgram()));

        runtime.GetGlobal("result").AsString.Should().Be("undefined,ReferenceError,false,object");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Shadow_tree_template_and_detached_elements_are_not_named()
    {
        using var page = PageWith("<div id=host></div><template><p id=inTemplate></p></template>");

        page.Run("""
            host.attachShadow({ mode: 'open' }).innerHTML = '<span id=inShadow></span>';
            (function () {
              var detached = document.createElement('div');
              detached.id = 'detached';
              var inert = document.implementation.createHTMLDocument('');
              inert.body.innerHTML = '<div id=inInert></div>';
            })();
            log([typeof inShadow, typeof inTemplate, typeof window.detached, typeof inInert].join());
            """);

        page.Log.Should().Equal("undefined,undefined,undefined,undefined");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Moving_an_element_out_of_a_shadow_tree_names_it_and_move_before_keeps_it()
    {
        using var page = PageWith("<div id=host></div><div id=target></div>");

        page.Run("""
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<span id=moved></span>';
            var span = root.firstChild;
            var before = typeof moved;
            target.moveBefore(span, null);
            var after = typeof moved;
            document.body.moveBefore(target, host);
            log([before, after, moved === span].join());
            """);

        page.Log.Should().Equal("undefined,object,true");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Inner_html_adds_and_removes_names()
    {
        using var page = PageWith("<div id=container></div>");

        page.Run("""
            container.innerHTML = '<b id=fromInner></b>';
            var a = typeof fromInner;
            container.innerHTML = '';
            log([a, typeof fromInner].join());
            """);

        page.Log.Should().Equal("object,undefined");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_with_statement_resolves_named_properties_of_window()
    {
        using var page = PageWith("<div id=o></div>");

        page.Run("""
            var r;
            with (window) { r = typeof o; }
            log([r, window[Symbol.unscopables] === undefined].join());
            """);

        page.Log.Should().Equal("object,true");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void An_iframe_name_reads_as_its_window_and_frames_see_only_their_own_document()
    {
        using var page = PageWith("<iframe name=child id=frameEl></iframe>");

        page.Run("""
            var w = frameEl.contentWindow;
            w.document.body.innerHTML = '<div id=inner></div>';
            log([child === w, typeof inner, w.inner === w.document.getElementById('inner'), typeof w.frameEl].join());
            """);

        page.Log.Should().Equal("true,undefined,true,undefined");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_global_read_site_follows_an_element_that_comes_and_goes()
    {
        using var page = PageWith("<div id=host></div>");

        page.Run("""
            var counter = 0;
            function read() { return typeof flicker; }
            function bump() { counter++; return counter; }
            var seen = [];
            var el = document.createElement('div');
            el.id = 'flicker';
            for (var i = 0; i < 30; i++) {
              if (i === 10) { document.body.appendChild(el); }
              if (i === 20) { el.remove(); }
              if (i % 10 === 0) { seen.push(read()); }
              bump();
            }
            document.body.appendChild(el);
            seen.push(read(), counter);
            log(seen.join());
            """);

        page.Log.Should().Equal("undefined,object,undefined,object,30");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Event_handler_attributes_and_javascript_urls_resolve_named_properties()
    {
        using var page = PageWith("<div id=target></div><button onclick=\"log('handler:' + target.localName)\"></button>");

        page.Run("""
            document.querySelector('button').click();
            location.href = 'javascript:log("url:" + typeof target)';
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("handler:div", "url:object");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void A_warm_inherited_read_keeps_the_prototype_member_when_an_element_takes_its_name()
    {
        using var page = PageWith("<div id=host></div>");

        page.Run("""
            function read() { return typeof addEventListener + ':' + typeof toString; }
            var seen = [];
            for (var i = 0; i < 5; i++) { seen.push(read()); }
            var a = document.createElement('div');
            a.id = 'addEventListener';
            document.body.appendChild(a);
            var t = document.createElement('img');
            t.name = 'toString';
            document.body.appendChild(t);
            seen.push(read(), window.addEventListener === EventTarget.prototype.addEventListener);
            log(seen.slice(4).join());
            """);

        page.Log.Should().Equal("function:function,function:function,true");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_warm_unmatched_read_resolves_once_an_element_takes_the_name()
    {
        using var page = PageWith("<div id=host></div>");

        page.Run("""
            function read() { return typeof later + ':' + typeof viaAttribute; }
            var seen = [];
            for (var i = 0; i < 5; i++) { seen.push(read()); }
            var el = document.createElement('div');
            el.id = 'later';
            document.body.appendChild(el);
            seen.push(read());
            var renamed = document.getElementById('host');
            renamed.id = 'viaAttribute';
            seen.push(read(), later === el, viaAttribute === renamed);
            log(seen.slice(4).join());
            """);

        page.Log.Should().Equal("undefined:undefined,object:undefined,object:object,true,true");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_warm_matched_read_stops_resolving_when_the_element_leaves()
    {
        using var page = PageWith("<div id=gone></div><form name=renamed></form>");

        page.Run("""
            function read() { return typeof gone + ':' + typeof renamed; }
            var seen = [];
            for (var i = 0; i < 5; i++) { seen.push(read()); }
            var el = gone;
            el.remove();
            seen.push(read());
            document.forms[0].name = 'other';
            seen.push(read());
            for (var j = 0; j < 5; j++) { read(); }
            document.body.appendChild(el);
            seen.push(read());
            log(seen.slice(4).join());
            """);

        page.Log.Should().Equal("object:object,undefined:object,undefined:undefined,object:undefined");
    }

    [SpecFact]
    [Spec("webidl", NamedPropertiesObject, NamedPropertiesObjectSection)]
    public void A_warm_unmatched_read_sees_later_globals_and_prototype_members()
    {
        using var page = PageWith("<div id=host></div>");

        page.Run("""
            function read() { return [typeof onProto, typeof onWindowProto, typeof ownLater].join('/'); }
            var seen = [];
            for (var i = 0; i < 5; i++) { seen.push(read()); }
            Object.prototype.onProto = 1;
            seen.push(read());
            Window.prototype.onWindowProto = 2;
            seen.push(read());
            globalThis.ownLater = 'x';
            seen.push(read());
            log(seen.slice(4).join());
            """);

        page.Log.Should().Equal(
            "undefined/undefined/undefined,number/undefined/undefined,number/number/undefined,number/number/string");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Deep_trees_and_many_names_are_handled_without_recursion()
    {
        using var page = PageWith("<div id=root></div>");

        page.Run("""
            var node = root;
            for (var i = 0; i < 20000; i++) {
              var child = document.createElement('div');
              node.appendChild(child);
              node = child;
            }
            node.id = 'deepest';
            var found = deepest === node;
            for (var j = 0; j < 20000; j++) { var e = document.createElement('i'); e.id = 'n' + j; document.body.appendChild(e); }
            var misses = 0;
            for (var k = 0; k < 20000; k++) { if (window['m' + k] === undefined) { misses++; } }
            root.remove();
            log([found, typeof deepest, misses, typeof n19999].join());
            """);

        page.Log.Should().Equal("true,undefined,20000,object");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void A_checked_read_resolves_while_the_element_is_in_the_tree()
    {
        var document = new Document();
        var html = document.AppendChild(document.CreateElement("html"));
        html.AppendChild(document.CreateElement("body"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, document, Js.Hosting.WindowState.Create("about:blank"));

        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser("""
            function read() { try { return comes.localName; } catch (e) { return e.name; } }
            var el = document.createElement('section');
            el.id = 'comes';
            var seen = [read()];
            document.body.appendChild(el);
            seen.push(read());
            el.remove();
            seen.push(read());
            document.body.appendChild(el);
            seen.push(read());
            result = seen.join();
            """).ParseProgram()));

        runtime.GetGlobal("result").AsString.Should().Be("ReferenceError,section,ReferenceError,section");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Document_write_replaces_the_named_elements()
    {
        using var page = new SessionPage();
        page.Run("""
            document.body.innerHTML = '<p id=old>old</p>';
            document.write('<!doctype html><p id=written>new</p>');
            document.body.setAttribute('data-r', [typeof old, typeof written, written.localName].join());
            """);

        page.Document.Body!.GetAttribute("data-r").Should().Be("undefined,object,p");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public void Many_matched_names_read_while_the_tree_changes()
    {
        using var page = PageWith("<div id=root></div>");

        page.Run("""
            for (var i = 0; i < 20000; i++) { var e = document.createElement('i'); e.id = 'm' + i; root.appendChild(e); }
            var total = 0;
            for (var k = 0; k < 20000; k++) {
              var el = window['m' + k];
              el.setAttribute('data-k', k);
              root.appendChild(document.createElement('b'));
              if (window['m' + ((k + 1) % 20000)].localName === 'i') { total++; }
            }
            log(total);
            """);

        page.Log.Should().Equal("20000");
    }

    [SpecFact]
    [Spec("html", NamedAccess, NamedAccessSection)]
    public async Task A_cross_origin_frame_name_is_named_only_when_an_element_also_carries_it()
    {
        await using var server = await LocalServer.Start(ctx => WriteHtml(ctx, "<p>child</p>"));
        await using var other = await LocalServer.Start(ctx => WriteHtml(ctx, "<p>other</p>"));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run($$"""
            var loaded = 0;
            function onFrameLoad() {
              if (++loaded < 2) { return; }
              var before = [sameFrame === same.contentWindow, typeof crossFrame, 'crossFrame' in window].join();
              var clash = document.createElement('div');
              clash.id = 'crossFrame';
              document.body.appendChild(clash);
              var denied;
              try { crossFrame.document; denied = 'readable'; } catch (e) { denied = e.name; }
              log(before + '|' + [crossFrame === cross.contentWindow, denied].join());
            }
            var same = document.createElement('iframe');
            same.name = 'sameFrame';
            same.onload = onFrameLoad;
            document.body.appendChild(same);
            same.src = {{System.Text.Json.JsonSerializer.Serialize(server.BaseUrl + "/child.html")}};
            var cross = document.createElement('iframe');
            cross.name = 'crossFrame';
            cross.onload = onFrameLoad;
            document.body.appendChild(cross);
            cross.src = {{System.Text.Json.JsonSerializer.Serialize(other.BaseUrl + "/child.html")}};
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true,undefined,false|true,SecurityError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/workers.html#the-workerglobalscope-common-interface", "10.2.1.1")]
    public async Task A_worker_global_has_no_named_properties()
    {
        using var page = new LoopbackPage("https://example.test/app/index.html");
        var source = "postMessage([typeof self.o, Object.prototype.toString.call(Object.getPrototypeOf(Object.getPrototypeOf(self)))].join());";
        page.Run($$"""
            document.body.innerHTML = '<div id=o></div>';
            var worker = new Worker('data:text/javascript;base64,{{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(source))}}');
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("undefined,[object WorkerGlobalScope]");
    }

    private static void WriteHtml(System.Net.HttpListenerContext ctx, string body)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + body + "</body></html>");
        ctx.Response.ContentType = "text/html";
        ctx.Response.OutputStream.Write(bytes);
    }
}
