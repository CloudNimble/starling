// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Reads of the Window's unforgeable members follow every change to
/// what they return, in loops hot enough to compile and through every way
/// script names them.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/nav-history-apis.html#the-window-object", "7.2.2")]
public sealed class WindowUnforgeableReadTests
{
    private static Document Page(string id)
    {
        var document = new Document();
        var html = (Element)document.AppendChild(document.CreateElement("html"));
        html.Id = id;
        html.AppendChild(document.CreateElement("head"));
        html.AppendChild(document.CreateElement("body"));
        return document;
    }

    private static string Run(JsRuntime runtime, string script)
    {
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(script).ParseProgram()));
        return JsValue.ToStringValue(runtime.GetGlobal("result"));
    }

    [SpecFact]
    public void A_second_install_rebinds_document_and_location_during_a_hot_loop()
    {
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, Page("one"), Js.Hosting.WindowState.Create("https://example.com/one"));
        var second = Page("two");
        runtime.SetGlobal("swap", JsValue.Object(new JsNativeFunction(runtime.Realm, "swap", 0, (_, _) =>
        {
            WindowBinding.Install(runtime, second, Js.Hosting.WindowState.Create("https://example.com/two"));
            return JsValue.Undefined;
        })));

        Run(runtime, """
            function read(n, at) {
              var seen = [];
              for (var i = 0; i < n; i++) {
                if (i === at) { swap(); }
                var seenNow = document.documentElement.id + '@' + location.pathname + '@' + (window === self) + '@' + (top === window);
                if (seen.indexOf(seenNow) < 0) { seen.push(seenNow); }
              }
              return seen.join();
            }
            result = read(50000, 40000) + '|' + [window.document, self.document, globalThis.document, Reflect.get(window, 'document'),
              Object.getOwnPropertyDescriptor(window, 'document').get.call(undefined)].map(d => d.documentElement.id).join()
              + '|' + Reflect.get(globalThis, 'location').href;
            """).Should().Be("one@/one@true@true,two@/two@true@true|two,two,two,two,two|https://example.com/two");
    }

    [SpecFact]
    public void Scopes_and_bindings_that_shadow_a_name_win_over_the_window_member()
    {
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, Page("page"), Js.Hosting.WindowState.Create("https://example.com/"));

        Run(runtime, """
            var out = [];
            function local() { var document = 'local'; for (var i = 0; i < 20000; i++) { document = document; } return document; }
            out.push(local());
            with ({ document: 'with', top: 'withTop' }) { out.push(document, top); }
            out.push((function (location) { return location; })('parameter'));
            var declared = [];
            try { (0, eval)('var document = 1;'); declared.push('var:ok'); } catch (e) { declared.push('var:' + e.name); }
            out.push(declared.join(), document.documentElement.id, typeof location.href);
            result = out.join('|');
            """).Should().Be("local|with|withTop|parameter|var:ok|page|string");
    }

    [SpecFact]
    public void A_global_let_cannot_take_an_unforgeable_name()
    {
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, Page("page"), Js.Hosting.WindowState.Create("https://example.com/"));

        var declare = () => Run(runtime, "let top = 1;");

        declare.Should().Throw<JsThrow>();
        Run(runtime, "result = (top === window) + ',' + document.documentElement.id;").Should().Be("true,page");
    }

    [SpecFact]
    public void A_frame_reads_its_top_level_window_not_its_own()
    {
        using var page = new SessionPage();
        page.Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            var readTop = child.Function('var t; for (var i = 0; i < 20000; i++) { t = top; } return t;');
            var nested = child.document.createElement('iframe');
            child.document.body.appendChild(nested);
            var readNestedTop = nested.contentWindow.Function('return top;');
            log([readTop() === window, readNestedTop() === window, child.top === window, readTop() === child].join());
            """);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("true,true,true,false");
    }
}
