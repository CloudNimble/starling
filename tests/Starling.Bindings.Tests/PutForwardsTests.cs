// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL [PutForwards]: assigning the attribute assigns the named attribute of its value.</summary>
[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#PutForwards", "3.3.17")]
public sealed class PutForwardsTests
{
    private static (string Result, List<string> Console) Run(string script)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        html.AppendChild(doc.CreateElement("head"));
        html.AppendChild(doc.CreateElement("body"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("https://example.com/page"), default);
        var console = new List<string>();
        runtime.Realm.ConsoleSink = (_, message) => console.Add(message);
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(script).ParseProgram()));
        return (JsValue.ToStringValue(runtime.GetGlobal("result")), console);
    }

    [SpecFact]
    public void Token_list_and_style_attributes_forward_to_their_value()
    {
        Run("""
            var e = document.createElement('div');
            e.classList = 'a b';
            e.part = 'p q';
            e.style = 'color: red';
            var link = document.createElement('link');
            link.relList = 'stylesheet';
            link.sizes = '16x16';
            link.blocking = 'render';
            var style = document.createElement('style');
            style.blocking = 'render';
            var script = document.createElement('script');
            script.blocking = 'render';
            var a = document.createElement('a');
            a.relList = 'noopener';
            var area = document.createElement('area');
            area.relList = 'nofollow';
            var form = document.createElement('form');
            form.relList = 'noreferrer';
            var iframe = document.createElement('iframe');
            iframe.sandbox = 'allow-scripts';
            var output = document.createElement('output');
            output.htmlFor = 'x y';
            var svgA = document.createElementNS('http://www.w3.org/2000/svg', 'a');
            svgA.relList = 'next';
            result = [e.className, e.getAttribute('part'), e.style.color, link.rel, link.getAttribute('sizes'),
              link.getAttribute('blocking'), style.getAttribute('blocking'), script.getAttribute('blocking'), a.rel, area.rel,
              form.rel, iframe.getAttribute('sandbox'), output.getAttribute('for'), svgA.getAttribute('rel')].join('|');
            """).Result.Should().Be("a b|p q|red|stylesheet|16x16|render|render|render|noopener|nofollow|noreferrer|allow-scripts|x y|next");
    }

    [SpecFact]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylerule-style", "6.4.3")]
    public void Rule_style_and_media_attributes_forward_to_their_value()
    {
        Run("""
            var style = document.head.appendChild(document.createElement('style'));
            style.textContent = 'p { color: red } @media print { a { color: red } }';
            var sheet = style.sheet;
            sheet.cssRules[0].style = 'color: blue';
            sheet.cssRules[1].media = 'screen';
            sheet.media = 'print';
            result = [sheet.cssRules[0].style.color, sheet.cssRules[1].media.mediaText, sheet.media.mediaText].join('|');
            """).Result.Should().Be("blue|screen|print");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-location", "3.1.3")]
    public void Assigning_document_location_navigates_like_location_href()
    {
        var (result, console) = Run("""
            document.location = '#frag';
            var hash = location.hash;
            document.location = 'https://example.com/other';
            var setter = Object.getOwnPropertyDescriptor(Document.prototype, 'location').set;
            var detached = document.implementation.createHTMLDocument('');
            var error = 'none';
            try { detached.location = 'https://example.com/ignored'; } catch (e) { error = e.name; }
            result = [hash, typeof setter, detached.location, error].join();
            """);
        result.Should().Be("#frag,function,,TypeError");
        console.Should().Equal("Navigation to https://example.com/other ignored: cross-document navigation is not wired.");
    }
}
