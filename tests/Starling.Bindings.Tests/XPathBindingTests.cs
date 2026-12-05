// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#xpath", "8 XPath")]
public sealed class XPathBindingTests
{
    private const string XPathResultUrl = "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult";
    private const string EvaluateUrl = "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-evaluate";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    // log() writes an attribute, which would invalidate XPath iterators, so results are buffered and
    // logged once after the script.
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("""
            var buffered = [];
            function out(value) { buffered.push(encodeURIComponent(String(value))); }
            function error(f) {
                try { f(); return 'none'; } catch (e) { return e.constructor.name + ':' + e.name; }
            }
            document.body.innerHTML = '<div id="main"><p id="one">1</p><p id="two" class="x">2</p><span>3</span></div><p id="three">4</p>';
            try {
            """ + script + """

            } finally {
                log(buffered.join(';'));
            }
            """);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-xpathresult", "XPathResult")]
    public void Interface_objects_follow_web_idl()
    {
        Results("""
            out(typeof XPathResult + ',' + typeof XPathExpression + ',' + typeof XPathEvaluator);
            out(error(function () { new XPathResult(); }));
            out(error(function () { new XPathExpression(); }));
            out(error(function () { XPathEvaluator(); }));
            out(new XPathEvaluator() instanceof XPathEvaluator);
            out(XPathEvaluator.length);
            out(XPathResult.ORDERED_NODE_SNAPSHOT_TYPE + ',' + XPathResult.prototype.FIRST_ORDERED_NODE_TYPE + ',' + XPathResult.ANY_TYPE);
            var result = document.evaluate('1', document);
            out(Object.prototype.toString.call(result));
            out(Object.prototype.toString.call(document.createExpression('1')));
            out(result.UNORDERED_NODE_ITERATOR_TYPE);
            out(typeof Object.getOwnPropertyDescriptor(XPathResult.prototype, 'resultType').get);
            out(document.evaluate.length + ',' + document.createExpression.length + ',' + XPathExpression.prototype.evaluate.length);
            """).Should().Equal(
                "function,function,function",
                "TypeError:TypeError",
                "TypeError:TypeError",
                "TypeError:TypeError",
                "true",
                "0",
                "7,9,0",
                "[object XPathResult]",
                "[object XPathExpression]",
                "4",
                "function",
                "2,1,1");
    }

    [SpecFact]
    [Spec("dom", EvaluateUrl, "evaluate")]
    public void Evaluate_returns_snapshot_nodes_in_document_order_as_the_page_wrappers()
    {
        Results("""
            var result = document.evaluate('//p[@id="three"] | //div/p', document, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
            out(result.resultType);
            out(result.snapshotLength);
            var ids = [];
            for (var i = 0; i < result.snapshotLength; i++) ids.push(result.snapshotItem(i).id);
            out(ids.join(','));
            out(result.snapshotItem(0) === document.getElementById('one'));
            out(result.snapshotItem(3));
            out(document.evaluate('count(//p)', document.body).numberValue);
            out(document.evaluate('string(id("two"))', document).stringValue);
            out(document.evaluate('//DIV/SPAN', document, null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue.textContent);
            out(document.evaluate('@class', document.getElementById('two'), null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue === document.getElementById('two').getAttributeNode('class'));
            """).Should().Equal("7", "3", "one,two,three", "true", "null", "3", "2", "3", "true");
    }

    [SpecFact]
    [Spec("dom", XPathResultUrl, "XPathResult")]
    public void Any_type_resolves_to_the_natural_type()
    {
        Results("""
            out(document.evaluate('1 + 1', document).resultType + ':' + document.evaluate('1 + 1', document).numberValue);
            out(document.evaluate('"a"', document).resultType + ':' + document.evaluate('"a"', document).stringValue);
            out(document.evaluate('1 = 1', document).resultType + ':' + document.evaluate('1 = 1', document).booleanValue);
            out(document.evaluate('//p', document).resultType);
            out(document.evaluate('//p', document, null, XPathResult.STRING_TYPE).stringValue);
            out(document.evaluate('//p', document, null, XPathResult.BOOLEAN_TYPE).booleanValue);
            out(document.evaluate('1 div 0', document).numberValue);
            out(document.evaluate('//nothing', document, null, XPathResult.FIRST_ORDERED_NODE_TYPE).singleNodeValue);
            """).Should().Equal("1:2", "2:a", "3:true", "4", "1", "true", "Infinity", "null");
    }

    [SpecFact]
    [Spec("dom", XPathResultUrl, "XPathResult")]
    public void Accessors_of_another_result_type_throw_type_error()
    {
        Results("""
            var number = document.evaluate('1', document);
            out(error(function () { return number.stringValue; }));
            out(error(function () { return number.booleanValue; }));
            out(error(function () { return number.singleNodeValue; }));
            out(error(function () { return number.snapshotLength; }));
            out(error(function () { number.iterateNext(); }));
            out(error(function () { number.snapshotItem(0); }));
            out(number.invalidIteratorState);
            out(error(function () { document.evaluate('1', document, null, XPathResult.ORDERED_NODE_ITERATOR_TYPE); }));
            out(error(function () { return Object.getOwnPropertyDescriptor(XPathResult.prototype, 'numberValue').get.call({}); }));
            """).Should().Equal(
                "TypeError:TypeError", "TypeError:TypeError", "TypeError:TypeError", "TypeError:TypeError",
                "TypeError:TypeError", "TypeError:TypeError", "false", "TypeError:TypeError", "TypeError:TypeError");
    }

    [SpecFact]
    [Spec("dom", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult-iterateNext", "iterateNext")]
    public void Iterator_becomes_invalid_after_a_document_mutation()
    {
        Results("""
            var result = document.evaluate('//p', document, null, XPathResult.ORDERED_NODE_ITERATOR_TYPE, null);
            out(result.iterateNext().id);
            out(result.invalidIteratorState);
            document.body.appendChild(document.createElement('p'));
            out(result.invalidIteratorState);
            out(error(function () { result.iterateNext(); }));
            var snapshot = document.evaluate('//p', document, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
            document.body.removeChild(document.body.lastChild);
            out(snapshot.snapshotLength);
            var done = document.evaluate('//span', document);
            done.iterateNext();
            out(done.iterateNext());
            """).Should().Equal("one", "false", "true", "DOMException:InvalidStateError", "4", "null");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#callbackdef-xpathnsresolver", "XPathNSResolver")]
    public void Resolver_can_be_a_function_an_object_or_a_node()
    {
        Results($$"""
            var svg = document.createElementNS('{{SvgNamespace}}', 's:svg');
            document.body.appendChild(svg);
            var asked = [];
            out(document.evaluate('count(//s:svg)', document, function (prefix) { asked.push(prefix); return '{{SvgNamespace}}'; }).numberValue);
            out(asked.join(','));
            var resolver = { lookupNamespaceURI: function (prefix) { return prefix === 's' ? '{{SvgNamespace}}' : null; } };
            out(document.evaluate('count(//s:*)', document, resolver).numberValue);
            out(document.createNSResolver(svg) === svg);
            out(new XPathEvaluator().createNSResolver(svg) === svg);
            out(document.evaluate('count(//s:svg)', document, document.createNSResolver(svg)).numberValue);
            out(document.evaluate('count(//svg)', document).numberValue);
            """).Should().Equal("1", "s", "1", "true", "true", "1", "0");
    }

    [SpecFact]
    [Spec("dom", EvaluateUrl, "evaluate")]
    public void Bad_expressions_prefixes_and_contexts_throw_the_named_errors()
    {
        Results("""
            out(error(function () { document.evaluate('foo(', document); }));
            out(error(function () { document.createExpression('//p['); }));
            out(error(function () { document.evaluate('//x:p', document); }));
            out(error(function () { document.evaluate('//x:p', document, function () { return null; }); }));
            out(error(function () { document.evaluate('.', document.createDocumentFragment()); }));
            out(error(function () { document.evaluate('.', document.doctype || document.implementation.createDocumentType('html', '', '')); }));
            out(error(function () { document.evaluate('.', {}); }));
            out(error(function () { document.evaluate('.', document, 5); }));
            out(error(function () { document.evaluate('count(1)', document); }));
            out(error(function () { document.evaluate('.', document, null, 10); }));
            out(error(function () { document.evaluate('//x:p', document, function () { throw new RangeError('stop'); }); }));
            out(error(function () { document.evaluate(); }));
            """).Should().Equal(
                "DOMException:SyntaxError",
                "DOMException:SyntaxError",
                "DOMException:NamespaceError",
                "DOMException:NamespaceError",
                "DOMException:NotSupportedError",
                "DOMException:NotSupportedError",
                "TypeError:TypeError",
                "TypeError:TypeError",
                "TypeError:TypeError",
                "DOMException:NotSupportedError",
                "RangeError:RangeError",
                "TypeError:TypeError");
    }

    [TestMethod]
    public void Deeply_nested_page_expressions_throw_syntax_error_instead_of_ending_the_host()
    {
        Results("""
            out(error(function () { document.evaluate('('.repeat(200000) + '1' + ')'.repeat(200000), document); }));
            out(error(function () { document.evaluate('p['.repeat(200000) + '1' + ']'.repeat(200000), document); }));
            out(document.evaluate(Array(200001).join('1+') + '1', document).numberValue);
            out(document.evaluate('-'.repeat(200001) + '1', document).numberValue);
            """).Should().Equal("DOMException:SyntaxError", "DOMException:SyntaxError", "200001", "-1");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-xpathexpression", "XPathExpression")]
    public void Compiled_expressions_evaluate_against_each_context_node()
    {
        Results("""
            var expression = new XPathEvaluator().createExpression('count(p)');
            out(expression instanceof XPathExpression);
            out(expression.evaluate(document.getElementById('main')).numberValue);
            out(expression.evaluate(document.body, XPathResult.STRING_TYPE).stringValue);
            var nodes = document.createExpression('p').evaluate(document.getElementById('main'), XPathResult.UNORDERED_NODE_SNAPSHOT_TYPE, null);
            out(nodes.snapshotLength);
            var reused = expression.evaluate(document.body, XPathResult.ANY_TYPE, nodes);
            out(reused === nodes);
            out(new XPathEvaluator().evaluate('name(*)', document.getElementById('main')).stringValue);
            out(error(function () { expression.evaluate(); }));
            """).Should().Equal("true", "2", "1", "2", "false", "p", "TypeError:TypeError");
    }
}
