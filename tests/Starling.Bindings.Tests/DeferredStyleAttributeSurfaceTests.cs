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
