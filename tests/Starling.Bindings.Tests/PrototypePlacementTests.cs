// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL §3.7.3: members live on the prototype of the interface that declares them.</summary>
[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#interface-prototype-object", "3.7.3")]
public sealed class PrototypePlacementTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n"
            + "function own(proto, names) { return names.filter(n => Object.prototype.hasOwnProperty.call(proto, n)).join(' ') || '-'; }\n"
            + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    public void Frame_and_style_sheet_members_live_on_their_element_interfaces()
    {
        Results("""
            var frameMembers = ['contentWindow', 'contentDocument'];
            out(own(Element.prototype, frameMembers.concat(['sheet'])));
            out([own(HTMLIFrameElement.prototype, frameMembers), own(HTMLFrameElement.prototype, frameMembers),
              own(HTMLObjectElement.prototype, frameMembers)].join('|'));
            out([own(HTMLStyleElement.prototype, ['sheet']), own(HTMLLinkElement.prototype, ['sheet']),
              own(SVGStyleElement.prototype, ['sheet'])].join('|'));
            var frame = document.body.appendChild(document.createElement('iframe'));
            var style = document.head.appendChild(document.createElement('style'));
            style.textContent = 'p { color: red }';
            var svgStyle = document.body.appendChild(document.createElementNS('http://www.w3.org/2000/svg', 'svg'))
              .appendChild(document.createElementNS('http://www.w3.org/2000/svg', 'style'));
            svgStyle.textContent = 'a {} b {}';
            out([typeof frame.contentWindow, frame.contentDocument !== null, style.sheet.cssRules.length, svgStyle.sheet.cssRules.length,
              document.createElement('object').contentWindow, 'contentWindow' in document.createElement('div')].join());
            """).Should().Equal(
                "-",
                "contentWindow contentDocument|contentWindow contentDocument|contentWindow contentDocument",
                "sheet|sheet|sheet",
                "object,true,1,2,,false");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#ref-for-dfn-class-string", "3.7.3")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#the-document-object", "3.1.1")]
    public void Platform_objects_report_their_class_string_in_their_own_realm_and_a_frame()
    {
        // HTML 3.1.1: HTMLDocument names the Document interface object, so an HTML document is a Document.
        Results("""
            var frame = document.body.appendChild(document.createElement('iframe'));
            var w = frame.contentWindow;
            var toString = Object.prototype.toString;
            [window, w].forEach(function (win) {
              out([String(win.document), toString.call(win), toString.call(win.document.body), String(win.document.createElement('p')),
                toString.call(win.location), toString.call(win.document.createTextNode('t')), toString.call(new win.Event('e'))].join());
            });
            """).Should().Equal(
                "[object Document],[object Window],[object HTMLBodyElement],[object HTMLParagraphElement],[object Location],[object Text],[object Event]",
                "[object Document],[object Window],[object HTMLBodyElement],[object HTMLParagraphElement],[object Location],[object Text],[object Event]");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-characterdata", "4.10")]
    public void Node_prototype_holds_only_Node_members()
    {
        Results("""
            var mixins = ['before', 'after', 'replaceWith', 'remove', 'append', 'prepend', 'replaceChildren',
              'data', 'length', 'substringData', 'appendData', 'insertData', 'deleteData', 'replaceData', 'splitText', 'wholeText'];
            out(own(Node.prototype, mixins));
            out(own(Element.prototype, ['serialize', 'autocompleteSuggestions', 'appendChild']));
            out(own(CharacterData.prototype, ['before', 'remove', 'data', 'length', 'substringData', 'appendData', 'insertData', 'deleteData', 'replaceData']));
            out([own(Text.prototype, ['splitText', 'wholeText']), own(DocumentType.prototype, ['before', 'remove']),
              own(Document.prototype, ['append', 'prepend'])].join('|'));
            out(['div', 'comment'].map(kind => {
              var node = kind === 'div' ? document.createElement('div') : document.createComment('c');
              return ['data', 'splitText', 'append'].map(n => n in node).join(' ');
            }).join('|'));
            var text = document.body.appendChild(document.createTextNode('abcd'));
            var tail = text.splitText(2);
            text.appendData('X');
            out([text.data, tail.data, text.wholeText, text.length, text.substringData(1, 2)].join());
            """).Should().Equal(
                "-",
                "-",
                "before remove data length substringData appendData insertData deleteData replaceData",
                "splitText wholeText|before remove|append prepend",
                "false false true|true false false",
                "abX,cd,abXcd,3,bX");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-textcontent", "4.4")]
    public void Node_members_are_not_copied_onto_derived_prototypes()
    {
        Results("""
            out([own(Element.prototype, ['cloneNode']), own(Document.prototype, ['textContent']),
              own(CharacterData.prototype, ['nodeValue', 'textContent'])].join('|'));
            document.body.innerHTML = '<p>a<b>b</b></p>';
            var p = document.body.firstChild, comment = document.createComment('c');
            var doctype = document.implementation.createDocumentType('html', '', '');
            document.textContent = 'x';
            doctype.textContent = 'y';
            comment.textContent = 'd';
            out([document.textContent, doctype.textContent, p.textContent, p.cloneNode(true).outerHTML,
              comment.nodeValue, document.body.firstChild === p].join());
            """).Should().Equal("-|-|-", ",,ab,<p>a<b>b</b></p>,d,true");
    }
}
