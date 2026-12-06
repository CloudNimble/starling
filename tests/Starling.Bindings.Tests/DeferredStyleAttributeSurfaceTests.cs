// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// A window installs the style attributes of <c>CSSStyleProperties.prototype</c> when script first reaches the
/// prototype. Script must see the same prototype and global object whichever way it reaches them first.
/// </summary>
[TestClass]
public sealed class DeferredStyleAttributeSurfaceTests
{
    private const string Cssom = "https://drafts.csswg.org/cssom/#cssstyleproperties";

    // Every own property of the prototype with its descriptor shape, then for-in order, Object.keys, the in and
    // hasOwnProperty results, and the global object's own names with the interface's descriptor.
    private const string Surface = """
        function describe(proto) {
          var names = Object.getOwnPropertyNames(proto);
          var shapes = names.map(function (n) {
            var d = Object.getOwnPropertyDescriptor(proto, n);
            return n + ':' + typeof d.get + typeof d.set + typeof d.value + d.writable + d.enumerable + d.configurable;
          });
          var forIn = [];
          for (var k in proto) { forIn.push(k); }
          var g = Object.getOwnPropertyDescriptor(globalThis, 'CSSStyleProperties');
          return [names.length, shapes.join(','), forIn.join(','), Object.keys(proto).join(','),
            'backgroundColor' in proto, 'background-color' in proto, 'webkitTransform' in proto, 'cssFloat' in proto,
            proto.hasOwnProperty('backgroundColor'), proto.hasOwnProperty('getPropertyValue'),
            Object.getOwnPropertyNames(globalThis).join(','),
            typeof g.value + g.writable + g.enumerable + g.configurable,
            Object.getPrototypeOf(proto) === CSSStyleDeclaration.prototype].join('|');
        }
        """;

    private static JsRuntime NewWindow()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return runtime;
    }

    private static string Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(Surface + source).ParseProgram();
        new JsVm(runtime).Run(JsCompiler.Compile(program));
        return runtime.GetGlobal("result").AsString;
    }

    [TestMethod]
    [DataRow("CSSStyleProperties.prototype")]
    [DataRow("Object.getPrototypeOf(document.body.style)")]
    [DataRow("Object.getPrototypeOf(getComputedStyle(document.body))")]
    [DataRow("Object.getOwnPropertyDescriptor(globalThis, 'CSSStyleProperties').value.prototype")]
    [DataRow("('backgroundColor' in document.body.style, Object.getPrototypeOf(document.body.style))")]
    [DataRow("(Object.getOwnPropertyNames(globalThis), Object.keys(globalThis), CSSStyleProperties.prototype)")]
    [Spec("cssom", Cssom, "6.7.1")]
    public void The_prototype_is_the_same_whichever_way_script_first_reaches_it(string firstReach)
    {
        var installed = NewWindow();
        IdlInterfaces.RunDeferredMembers(installed.Realm, "CSSStyleProperties");
        var expected = Eval(installed, "result = describe(CSSStyleProperties.prototype);");

        var actual = Eval(NewWindow(), $"result = describe({firstReach});");

        actual.Should().Be(expected);
        expected.Should().Contain("|true|true|true|true|true|false|");
    }

    // A window whose style attributes and CSSStyleProperties global are in place before any script runs.
    private static JsRuntime EagerWindow()
    {
        var runtime = NewWindow();
        IdlInterfaces.RunDeferredMembers(runtime.Realm, "CSSStyleProperties");
        _ = runtime.Realm.GlobalObject.Get("CSSStyleProperties");
        return runtime;
    }

    // Each probe is the first script of its window. Wherever it reaches the prototype or the global from, it must see
    // what it sees when both were installed eagerly.
    [TestMethod]
    [DataRow("var s = Object.getPrototypeOf(document.body.style); result = [s.hasOwnProperty('color'), typeof Object.getOwnPropertyDescriptor(s, 'color').get, Reflect.ownKeys(s).length, describe(s)].join('#');")]
    [DataRow("var s = Object.getPrototypeOf(getComputedStyle(document.body)); result = [Reflect.ownKeys(s).length, getComputedStyle(document.body).display, describe(s)].join('#');")]
    [DataRow("class S extends CSSStyleProperties {} result = ['color' in S.prototype, Reflect.ownKeys(Object.getPrototypeOf(S.prototype)).length].join('#');")]
    [DataRow("var o = Object.create(CSSStyleProperties.prototype); var k = []; for (var n in o) { k.push(n); } result = ['color' in o, k.length, k.slice(0, 5).join()].join('#');")]
    [DataRow("var o = {}; Object.setPrototypeOf(o, Object.getPrototypeOf(document.body.style)); result = ['color' in o, typeof Object.getOwnPropertyDescriptor(Object.getPrototypeOf(o), 'marginTop').get].join('#');")]
    [DataRow("var p = new Proxy(Object.getPrototypeOf(document.body.style), {}); result = [Reflect.ownKeys(p).length, 'color' in p, typeof Object.getOwnPropertyDescriptor(p, 'color').get].join('#');")]
    [DataRow("var k = []; for (var n in document.body.style) { k.push(n); } result = k.length + ':' + k.slice(0, 8).join();")]
    [DataRow("function r(o) { return o.color; } var a = [r(Object.create(CSSStyleDeclaration.prototype)), r({ color: 1 })]; var s = document.body.style; s.color = 'red'; for (var i = 0; i < 4; i++) { a.push(r(s)); } var c = getComputedStyle(document.body); for (var i = 0; i < 4; i++) { a.push(typeof r(c)); } result = a.join();")]
    [DataRow("var d = Object.getOwnPropertyDescriptors(globalThis).CSSStyleProperties; result = [typeof d.value, d.value === CSSStyleProperties, d.writable, d.enumerable, d.configurable].join('#');")]
    [DataRow("Object.defineProperty(globalThis, 'CSSStyleProperties', { writable: false }); var d = Object.getOwnPropertyDescriptor(globalThis, 'CSSStyleProperties'); result = [typeof CSSStyleProperties, d.writable, 'color' in document.body.style].join('#');")]
    [DataRow("Object.defineProperty(globalThis, 'CSSStyleProperties', { enumerable: true }); result = [typeof CSSStyleProperties, Object.keys(globalThis).indexOf('CSSStyleProperties') >= 0].join('#');")]
    [DataRow("let result; Object.freeze(globalThis); result = [typeof CSSStyleProperties, Object.isFrozen(globalThis), 'color' in document.body.style].join('#');")]
    [DataRow("let result; Object.seal(globalThis); result = [typeof CSSStyleProperties, Object.getOwnPropertyDescriptor(globalThis, 'CSSStyleProperties').configurable].join('#');")]
    [DataRow("CSSStyleProperties = 5; result = [CSSStyleProperties, 'color' in document.body.style, typeof Object.getOwnPropertyDescriptor(Object.getPrototypeOf(document.body.style), 'color').get].join('#');")]
    [DataRow("delete globalThis.CSSStyleProperties; result = [typeof globalThis.CSSStyleProperties, 'CSSStyleProperties' in globalThis, 'color' in document.body.style].join('#');")]
    [DataRow("Object.defineProperty(globalThis, 'CSSStyleProperties', { value: 7 }); result = [CSSStyleProperties, 'color' in document.body.style].join('#');")]
    [DataRow("with (globalThis) { result = [typeof CSSStyleProperties, CSSStyleProperties === globalThis.CSSStyleProperties].join('#'); }")]
    [DataRow("result = [typeof Reflect.get(globalThis, 'CSSStyleProperties'), Reflect.has(globalThis, 'CSSStyleProperties'), typeof Object.getOwnPropertyDescriptor(new Proxy(globalThis, {}), 'CSSStyleProperties').value].join('#');")]
    [Spec("cssom", Cssom, "6.7.1")]
    public void A_first_script_sees_what_an_eager_installation_shows(string probe)
    {
        var expected = Eval(EagerWindow(), probe);

        var actual = Eval(NewWindow(), probe);

        actual.Should().Be(expected);
    }

    // The parent reaches the frame's prototype or global before any script of the frame runs. The frame's prototype must
    // match the parent's, which the parent reaches through its own global.
    [TestMethod]
    [DataRow("w.CSSStyleProperties.prototype")]
    [DataRow("Object.getPrototypeOf(w.document.body.style)")]
    [DataRow("Object.getPrototypeOf(w.getComputedStyle(w.document.body))")]
    [DataRow("Object.getOwnPropertyDescriptors(w).CSSStyleProperties.value.prototype")]
    [DataRow("Reflect.getOwnPropertyDescriptor(w, 'CSSStyleProperties').value.prototype")]
    [Spec("cssom", Cssom, "6.7.1")]
    public void A_frame_prototype_reached_first_from_the_parent_matches_an_installed_one(string firstReach)
    {
        using var page = new SessionPage();

        page.Run($$"""
            function shape(proto) {
              var forIn = [];
              for (var k in proto) { forIn.push(k); }
              return Reflect.ownKeys(proto).map(function (n) {
                var d = Reflect.getOwnPropertyDescriptor(proto, n);
                return String(n) + ':' + typeof d.get + typeof d.set + typeof d.value + d.writable + d.enumerable + d.configurable;
              }).join(',') + '|' + forIn.join(',');
            }
            var w = document.body.appendChild(document.createElement('iframe')).contentWindow;
            var reached = {{firstReach}};
            log([reached === w.CSSStyleProperties.prototype, shape(reached) === shape(CSSStyleProperties.prototype),
              'color' in w.document.body.style, Reflect.ownKeys(reached).length > 100].join());
            """);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("true,true,true,true");
    }

    [SpecFact]
    [Spec("cssom", Cssom, "6.7.1")]
    public void A_host_reads_style_properties_through_the_engine_before_script_reaches_the_prototype()
    {
        string Read(JsRuntime runtime)
        {
            var body = runtime.GetProperty(runtime.GetProperty(runtime.Realm.GlobalObject, "document").AsObject, "body").AsObject;
            ((Element)DomWrappers.UnwrapNode(JsValue.Object(body))!).SetAttribute("style", "background-color: red");
            var style = runtime.GetProperty(body, "style").AsObject;
            var prototype = style.GetPrototypeOf()!;
            return string.Join('#',
                runtime.GetProperty(style, "backgroundColor").AsString,
                runtime.GetProperty(style, "background-color").AsString,
                style.Get("color").IsUndefined,
                prototype.Get("marginTop").IsUndefined,
                prototype.GetOwnPropertyDescriptor("marginTop") is { IsAccessor: true },
                runtime.GetGlobal("CSSStyleProperties").IsObject);
        }

        Read(NewWindow()).Should().Be(Read(EagerWindow()));
    }

    [SpecFact]
    [Spec("cssom", Cssom, "6.7.1")]
    public void The_global_object_lists_the_interface_in_the_same_place_before_and_after_script_reaches_it()
    {
        var runtime = NewWindow();

        var result = Eval(runtime, """
            var before = Object.getOwnPropertyNames(globalThis).join(',');
            void CSSStyleProperties.prototype;
            var after = Object.getOwnPropertyNames(globalThis).join(',');
            result = [after === before, before.split(',').indexOf('CSSStyleProperties') >= 0].join('|');
            """);

        result.Should().Be("true|true");
    }

    [SpecFact]
    [Spec("cssom", Cssom, "6.7.1")]
    public void Style_attributes_work_on_a_declaration_reached_before_the_interface()
    {
        var runtime = NewWindow();

        var result = Eval(runtime, """
            var s = document.body.style;
            s.backgroundColor = 'red';
            s['margin-top'] = '1px';
            s.cssFloat = 'left';
            result = [s.backgroundColor, s.marginTop, s['margin-top'], s.float, s.getPropertyValue('float')].join('|');
            """);

        result.Should().Be("red|1px|1px|left|left");
    }
}
