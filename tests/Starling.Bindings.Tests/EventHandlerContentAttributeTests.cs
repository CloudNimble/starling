// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Event handler content attributes such as <c>onclick="…"</c>: the raw
/// handler they set, its lazy compilation, and the event handler processing
/// algorithm that runs it.
/// </summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#event-handler-content-attributes", "8.1.8.1")]
public sealed class EventHandlerContentAttributeTests
{
    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#the-event-handler-processing-algorithm", "8.1.8.1")]
    public void Attribute_parsed_before_scripting_runs_with_the_element_as_this()
    {
        var page = Run("""
            var log = [];
            document.getElementById('b').click();
            result = log.join();
            """, before: (doc, body) =>
        {
            var button = doc.CreateElement("button");
            button.SetAttribute("id", "b");
            button.SetAttribute("onclick", "log.push(this.id + ':' + event.type + ':' + (event instanceof MouseEvent))");
            body.AppendChild(button);
        });

        page.Result.Should().Be("b:click:true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#event-handler-attributes", "8.1.8.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#event-handler-idl-attributes", "8.1.8.1")]
    public void Content_attribute_and_IDL_attribute_share_one_handler()
    {
        Run("""
            var log = [];
            var d = document.createElement('div');
            d.setAttribute('onclick', 'return 1');
            var f = d.onclick;
            var compiled = [typeof f, f.name, f.length, d.onclick === f].join(':');
            d.onclick = function () { log.push('idl'); };
            var attribute = d.getAttribute('onclick');
            d.click();
            d.removeAttribute('onclick');
            var removed = d.onclick === null;
            d.click();
            d.setAttribute('onclick', "log.push('attr')");
            d.click();
            result = [compiled, attribute, log.join(), removed].join('|');
            """).Result.Should().Be("function:onclick:1:true|return 1|idl,attr|true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#activate-an-event-handler", "8.1.8.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#deactivate-an-event-handler", "8.1.8.1")]
    public void Handler_runs_where_it_first_became_non_null()
    {
        Run("""
            var log = [];
            var d = document.createElement('div');
            d.addEventListener('click', function () { log.push('a'); });
            d.setAttribute('onclick', "log.push('h1')");
            d.addEventListener('click', function () { log.push('b'); });
            d.setAttribute('onclick', "log.push('h2')");
            d.click();
            var first = log.join();
            log = [];
            d.onclick = null;
            d.onclick = function () { log.push('h3'); };
            d.click();
            result = first + '|' + log.join();
            """).Result.Should().Be("a,h2,b|a,b,h3");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#the-event-handler-processing-algorithm", "8.1.8.1")]
    public void Returning_false_cancels_the_event()
    {
        Run("""
            var d = document.createElement('div');
            function fire() {
                var e = new MouseEvent('click', { cancelable: true });
                d.dispatchEvent(e);
                return e.defaultPrevented;
            }
            d.setAttribute('onclick', 'return false');
            var falsy = fire();
            d.setAttribute('onclick', 'return 0');
            var zero = fire();
            d.setAttribute('onclick', 'return true');
            var truthy = fire();
            var submitted = 0;
            var form = document.createElement('form');
            document.body.appendChild(form);
            form.setAttribute('onsubmit', 'submitted++; return false');
            form.requestSubmit();
            result = [falsy, zero, truthy, submitted].join();
            """).Result.Should().Be("true,false,false,1");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#getting-the-current-value-of-the-event-handler", "8.1.8.1")]
    public void Handler_scope_is_the_element_then_its_form_owner_then_the_document()
    {
        Run("""
            var value = 'global', method = 'global', URL = 'global';
            var form = document.createElement('form');
            form.setAttribute('method', 'post');
            form.innerHTML = '<button id="b" value="btn" ' +
                'onclick="out = [value, method, URL === document.URL, typeof getElementById].join()"></button>';
            document.body.appendChild(form);
            var div = document.createElement('div');
            div.setAttribute('onclick', 'inDiv = method');
            form.appendChild(div);
            document.getElementById('b').click();
            div.click();
            result = out + '|' + inDiv;
            """).Result.Should().Be("btn,post,true,function|global");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#getting-the-current-value-of-the-event-handler", "8.1.8.1")]
    public void Handler_with_a_syntax_error_reports_once_when_first_needed_and_becomes_null()
    {
        var page = Run("""
            var reports = [];
            window.onerror = function (message) { reports.push(message); };
            var d = document.createElement('div');
            d.setAttribute('onclick', '}');
            var beforeUse = reports.length;
            d.click();
            d.click();
            result = [beforeUse, reports.length, /SyntaxError/.test(reports[0]), d.onclick, d.getAttribute('onclick')].join();
            """);

        page.Result.Should().Be("0,1,true,,}");
        page.Errors.Should().ContainSingle().Which.Should().Contain("SyntaxError");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#window-reflecting-body-element-event-handler-set", "8.1.8.2")]
    public void Body_attributes_set_the_window_handlers()
    {
        Run("""
            var log = [];
            window.dispatchEvent(new Event('load'));
            document.body.dispatchEvent(new Event('load'));
            var reports = [];
            var d = document.createElement('div');
            d.addEventListener('click', function () { throw new RangeError('boom'); });
            d.click();
            result = [log.join(), window.onload === document.body.onload, typeof window.onload, reports.join()].join('|');
            """, before: (_, body) =>
        {
            body.SetAttribute("onload", "log.push(this === window, typeof event)");
            body.SetAttribute("onerror", "reports.push(typeof event, typeof source, lineno, colno, error instanceof RangeError)");
        }).Result.Should().Be(
            "true,object|true|function|string,string,6,43,true", "the throw statement is at line 6, column 43 of the script");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#getting-the-current-value-of-the-event-handler", "8.1.8.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#concept-n-noscript", "8.1.3.5")]
    public void Handlers_in_a_document_without_a_browsing_context_do_not_run_until_adopted()
    {
        Run("""
            var parsed = document.implementation.createHTMLDocument('');
            parsed.body.innerHTML = '<div onclick="ranParsed = true"></div>';
            parsed.body.firstChild.click();
            var template = document.createElement('template');
            template.innerHTML = '<div onclick="ranTemplate = true"></div>';
            var node = template.content.firstChild;
            node.click();
            var before = [typeof ranParsed, typeof ranTemplate, parsed.body.firstChild.onclick].join();
            document.body.appendChild(node);
            node.click();
            result = before + '|' + typeof ranTemplate;
            """).Result.Should().Be("undefined,undefined,|boolean");
    }

    private sealed record Page(string Result, IReadOnlyList<string> Errors);

    private static Page Run(string source, Action<Document, Element>? before = null)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        before?.Invoke(doc, body);
        var runtime = new JsRuntime();
        var errors = new List<string>();
        runtime.Realm.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                errors.Add(message);
            }
        };
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var chunk = JsCompiler.Compile(new JsParser(source).ParseProgram());
        new JsVm(runtime).Run(chunk);
        return new Page(JsValue.ToStringValue(runtime.GetGlobal("result")), errors);
    }
}
