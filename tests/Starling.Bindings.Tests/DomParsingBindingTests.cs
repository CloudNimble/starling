// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class DomParsingBindingTests
{
    private const string DomParsingUrl = "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-parsing-and-serialization";
    private const string SerializationUrl = "https://w3c.github.io/DOM-Parsing/#xml-serialization";
    private const string InsertAdjacentUrl = "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-element-insertadjacenthtml";

    // log() joins values with ';', which serialized markup can contain.
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("html", DomParsingUrl, "8.5.1")]
    public void ParseFromString_html_creates_a_scriptless_html_document_at_the_page_url()
    {
        Results("""
            var doc = new DOMParser().parseFromString('<p id=a>x</p><script>document.x = 1<\/script><noscript><i>n</i></noscript>', 'text/html');
            out(doc.contentType);
            out(doc.URL);
            out(doc.baseURI);
            out(doc.characterSet);
            out(doc.location);
            out(doc.compatMode);
            out(doc.getElementById('a').namespaceURI);
            out(doc.x);
            out(doc.querySelector('noscript').firstChild.localName);
            out(doc === document);
            """).Should().Equal(
                "text/html", SessionPage.Url, SessionPage.Url, "UTF-8", "null", "BackCompat",
                "http://www.w3.org/1999/xhtml", "undefined", "i", "false");
    }

    [SpecFact]
    [Spec("html", DomParsingUrl, "8.5.1")]
    public void ParseFromString_xml_types_create_a_document_with_the_given_content_type()
    {
        Results("""
            ['text/xml', 'application/xml', 'application/xhtml+xml', 'image/svg+xml'].forEach(function (type) {
                var doc = new DOMParser().parseFromString('<foo xmlns:p="urn:p" p:a="1"><bar/></foo>', type);
                out(doc.contentType + ' ' + (doc instanceof XMLDocument) + ' ' + (doc instanceof Document) + ' '
                    + doc.documentElement.namespaceURI + ' ' + doc.documentElement.firstChild.localName + ' '
                    + doc.documentElement.getAttributeNS('urn:p', 'a') + ' ' + doc.URL + ' ' + doc.readyState);
            });
            """).Should().Equal(
                $"text/xml false true null bar 1 {SessionPage.Url} complete",
                $"application/xml false true null bar 1 {SessionPage.Url} complete",
                $"application/xhtml+xml false true null bar 1 {SessionPage.Url} complete",
                $"image/svg+xml false true null bar 1 {SessionPage.Url} complete");
    }

    [SpecFact]
    [Spec("html", DomParsingUrl, "8.5.1")]
    public void ParseFromString_xml_well_formedness_error_returns_a_parsererror_document()
    {
        Results("""
            var doc = new DOMParser().parseFromString('<span x:test="testing">1</span>', 'image/svg+xml');
            out(doc.documentElement.localName);
            out(doc.documentElement.namespaceURI);
            out(doc.contentType);
            out(doc.getElementsByTagName('span').length);
            """).Should().Equal("parsererror", "http://www.mozilla.org/newlayout/xml/parsererror.xml", "image/svg+xml", "0");
    }

    [SpecFact]
    [Spec("html", DomParsingUrl, "8.5.1")]
    public void ParseFromString_rejects_an_unsupported_type_with_TypeError()
    {
        Results("""
            var parser = new DOMParser();
            try { parser.parseFromString('', 'text/foo'); out('no error'); }
            catch (e) { out(e instanceof TypeError); }
            try { parser.parseFromString('', 'TEXT/HTML'); out('no error'); }
            catch (e) { out(e instanceof TypeError); }
            try { DOMParser(); out('no error'); }
            catch (e) { out(e instanceof TypeError); }
            """).Should().Equal("true", "true", "true");
    }

    [SpecFact]
    [Spec("dom-parsing", SerializationUrl, "5.2.1")]
    public void SerializeToString_writes_namespace_declarations_and_prefixes()
    {
        Results("""
            function parse(s) { return new DOMParser().parseFromString(s, 'text/xml').documentElement; }
            function ser(n) { return new XMLSerializer().serializeToString(n); }
            var root = parse('<root><child1>value1</child1></root>');
            var another = root.ownerDocument.createElementNS('urn:foo', 'another');
            var child1 = root.firstChild;
            root.replaceChild(another, child1);
            another.appendChild(child1);
            out(ser(root));
            out(ser(parse('<root xmlns="u1"><child xmlns="u1"/></root>')));
            var r = parse('<r xmlns:xx="uri"></r>');
            r.setAttributeNS('uri2', 'xx:name', 'value');
            out(ser(r));
            var r2 = parse('<root xmlns:x="uri1"><table xmlns="uri1"></table></root>');
            out(ser(r2));
            var r3 = parse('<root/>');
            r3.appendChild(r3.ownerDocument.createElementNS('http://www.w3.org/XML/1998/namespace', 'foo'));
            out(ser(r3));
            var r4 = parse('<root xmlns:p="uri1"><child/></root>');
            r4.firstChild.setAttributeNS('uri2', 'p:foobar', 'v');
            out(ser(r4));
            var r5 = parse('<package/>');
            r5.setAttribute('xmlns', 'urn:opf');
            out(ser(r5));
            """).Should().Equal(
                "<root><another xmlns=\"urn:foo\"><child1 xmlns=\"\">value1</child1></another></root>",
                "<root xmlns=\"u1\"><child/></root>",
                "<r xmlns:xx=\"uri\" xmlns:ns1=\"uri2\" ns1:name=\"value\"/>",
                "<root xmlns:x=\"uri1\"><x:table xmlns=\"uri1\"/></root>",
                "<root><xml:foo/></root>",
                "<root xmlns:p=\"uri1\"><child xmlns:ns1=\"uri2\" ns1:foobar=\"v\"/></root>",
                "<package/>");
    }

    [SpecFact]
    [Spec("dom-parsing", SerializationUrl, "5.2.1")]
    public void SerializeToString_escapes_and_serializes_every_node_type()
    {
        Results("""
            function ser(n) { return new XMLSerializer().serializeToString(n); }
            var doc = new DOMParser().parseFromString('<!DOCTYPE foo [ <!ENTITY x "y"> ]><foo>&x;<?pi data?><!--c--><![CDATA[<a>]]></foo>', 'text/xml');
            out(ser(doc));
            out(ser(doc.doctype));
            var root = doc.documentElement;
            root.setAttribute('a', '<&"\t\n\r>');
            root.appendChild(doc.createTextNode('<&>'));
            out(ser(root));
            var img = document.createElement('img');
            out(ser(img));
            img.appendChild(document.createElement('b'));
            out(ser(img));
            var fragment = new DocumentFragment();
            fragment.append(document.createElement('div'), document.createElement('br'));
            out(ser(fragment));
            out(ser(document.createAttribute('foo')));
            """).Should().Equal(
                "<!DOCTYPE foo><foo>y<?pi data?><!--c--><![CDATA[<a>]]></foo>",
                "<!DOCTYPE foo>",
                "<foo a=\"&lt;&amp;&quot;&#9;&#xA;&#xD;>\">y<?pi data?><!--c--><![CDATA[<a>]]>&lt;&amp;&gt;</foo>",
                "<img xmlns=\"http://www.w3.org/1999/xhtml\" />",
                "<img xmlns=\"http://www.w3.org/1999/xhtml\"><b></b></img>",
                "<div xmlns=\"http://www.w3.org/1999/xhtml\"></div><br xmlns=\"http://www.w3.org/1999/xhtml\" />",
                "");
    }

    [SpecFact]
    [Spec("html", InsertAdjacentUrl, "8.5.3")]
    public void InsertAdjacentHtml_and_outerHtml_reject_a_missing_or_document_parent()
    {
        Results("""
            var div = document.createElement('div');
            try { document.documentElement.insertAdjacentHTML('beforebegin', '<b></b>'); out('no error'); }
            catch (e) { out(e.name); }
            try { div.insertAdjacentHTML('afterend', '<b></b>'); out('no error'); }
            catch (e) { out(e.name); }
            try { document.documentElement.outerHTML = '<p></p>'; out('no error'); }
            catch (e) { out(e.name); }
            """).Should().Equal("NoModificationAllowedError", "NoModificationAllowedError", "NoModificationAllowedError");
    }
}
