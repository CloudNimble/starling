// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL <c>[SameObject]</c> attributes and the live collections behind them.</summary>
[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#SameObject", "3.3.24")]
public sealed class SameObjectBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    public void Collection_attributes_return_the_same_object_on_every_read()
    {
        Results("""
            var div = document.body.appendChild(document.createElement('div'));
            var names = ['images', 'embeds', 'plugins', 'links', 'forms', 'scripts', 'anchors', 'applets', 'children', 'childNodes'];
            out(names.map(n => document[n] === document[n]).join());
            out([div.children === div.children, div.childNodes === div.childNodes, div.classList === div.classList,
              div.attributes === div.attributes, div.style === div.style, div.dataset === div.dataset].join());
            """).Should().Equal(
                "true,true,true,true,true,true,true,true,true,true",
                "true,true,true,true,true,true");
    }

    [SpecFact]
    public void Form_shadow_font_and_window_attributes_return_the_same_object()
    {
        Results("""
            customElements.define('x-s', class extends HTMLElement {});
            var internals = document.body.appendChild(document.createElement('x-s')).attachInternals();
            var form = document.body.appendChild(document.createElement('form'));
            var input = form.appendChild(document.createElement('input'));
            input.id = 'i';
            var label = document.body.appendChild(document.createElement('label'));
            label.htmlFor = 'i';
            var select = form.appendChild(document.createElement('select'));
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            out([internals.states === internals.states, input.validity === input.validity, input.labels === input.labels,
              form.elements === form.elements, select.options === select.options, select.selectedOptions === select.selectedOptions,
              host.shadowRoot === root, document.fonts === document.fonts, window.navigation === window.navigation,
              window.visualViewport === window.visualViewport].join());
            """).Should().Equal("true,true,true,true,true,true,true,true,true,true");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-childnodes", "4.4")]
    public void ChildNodes_is_a_live_NodeList()
    {
        Results("""
            var div = document.body.appendChild(document.createElement('div'));
            var list = div.childNodes;
            out(list instanceof NodeList && !Array.isArray(list));
            var a = div.appendChild(document.createElement('a'));
            var t = div.appendChild(document.createTextNode('t'));
            out(list.length + ',' + (list[0] === a) + ',' + (list.item(1) === t) + ',' + (list[2] === undefined));
            div.insertBefore(document.createComment('c'), a);
            out(list.length + ',' + list[0].nodeType + ',' + (list[1] === a) + ',' + (list[2] === t));
            div.removeChild(a);
            out(list.length + ',' + (list[1] === t) + ',' + [...list].length);
            var b = document.body.appendChild(document.createElement('b'));
            b.moveBefore(t, null);
            out(list.length + ',' + b.childNodes.length + ',' + (b.childNodes[0] === t));
            div.replaceChildren();
            out(list.length + ',' + (list[0] === undefined));
            """).Should().Equal("true", "2,true,true,true", "3,8,true,true", "2,true,2", "1,1,true", "0,true");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-iterators", "3.7.9")]
    public void Value_iterators_over_an_indexed_getter_are_the_Array_prototype_functions()
    {
        Results("""
            var div = document.body.appendChild(document.createElement('div'));
            div.className = 'a b';
            div.append(document.createElement('i'), 't');
            var names = ['entries', 'keys', 'values', 'forEach'];
            var shape = (proto, n) => {
              var d = Object.getOwnPropertyDescriptor(proto, n);
              return (d.value === Array.prototype[n] ? 'same' : 'other') + (d.writable ? 'w' : '') + (d.enumerable ? 'e' : '') + (d.configurable ? 'c' : '');
            };
            var iterator = proto => {
              var d = Object.getOwnPropertyDescriptor(proto, Symbol.iterator);
              return (d.value === Array.prototype[Symbol.iterator] ? 'same' : 'other') + (d.writable ? 'w' : '') + (d.enumerable ? 'e' : '') + (d.configurable ? 'c' : '');
            };
            [NodeList.prototype, DOMTokenList.prototype, CSSNumericArray.prototype, CSSTransformValue.prototype, CSSUnparsedValue.prototype]
              .forEach(proto => out(names.map(n => shape(proto, n)).concat(iterator(proto)).join(' ')));
            var seen = [];
            div.childNodes.forEach((node, i, list) => seen.push(i + ':' + node.nodeName + ':' + (list === div.childNodes)));
            out([seen.join(' '), [...div.childNodes.keys()].join(), [...div.classList.entries()].join('|'), [...div.classList].join()].join(' / '));
            """).Should().Equal(
                "samewec samewec samewec samewec samewc",
                "samewec samewec samewec samewec samewc",
                "samewec samewec samewec samewec samewc",
                "samewec samewec samewec samewec samewc",
                "samewec samewec samewec samewec samewc",
                "0:I:true 1:#text:true / 0,1 / 0,a|1,b / a,b");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-childnodes", "4.4")]
    public void Reading_childNodes_of_a_large_element_does_not_copy_per_read()
    {
        var watch = Stopwatch.StartNew();
        Results("""
            var div = document.createElement('div');
            for (var i = 0; i < 50000; i++) { div.appendChild(document.createElement('i')); }
            var count = 0;
            for (var j = 0; j < div.childNodes.length; j++) { if (div.childNodes[j].localName === 'i') { count++; } }
            while (div.childNodes.length) { div.removeChild(div.childNodes[0]); }
            out(count + ',' + div.childNodes.length);
            """).Should().Equal("50000,0");
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/tables.html#dom-table-rows", "4.9.1")]
    public void Table_and_map_collections_are_live_and_ordered()
    {
        Results("""
            document.body.innerHTML = '<table id=t><tfoot><tr id=f></tr></tfoot><tbody><tr id=b1><td id=c1></td><th id=c2></th></tr></tbody>'
              + '<thead><tr id=h></tr></thead><tbody><tr id=b2></tr></tbody></table><map id=m><div><area id=a1></div><area id=a2></map>';
            var table = document.getElementById('t');
            var ids = c => [...c].map(e => e.id).join(' ');
            var rows = table.rows, bodies = table.tBodies, cells = document.getElementById('b1').cells;
            var areas = document.getElementById('m').areas;
            out([ids(rows), bodies.length, ids(table.tBodies[0].rows), ids(cells), ids(areas)].join('|'));
            out([rows === table.rows, bodies === table.tBodies, cells === document.getElementById('b1').cells, areas === document.getElementById('m').areas].join());
            table.appendChild(document.createElement('tr')).id = 'direct';
            document.getElementById('b1').appendChild(document.createElement('td')).id = 'c3';
            document.getElementById('m').appendChild(document.createElement('area')).id = 'a3';
            out([ids(rows), ids(cells), ids(areas), rows.namedItem('h') === document.getElementById('h')].join('|'));
            out([table instanceof HTMLTableElement && 'rows' in HTMLTableElement.prototype, 'tBodies' in HTMLElement.prototype,
              'cells' in HTMLTableRowElement.prototype, 'rows' in HTMLTableSectionElement.prototype, 'areas' in HTMLMapElement.prototype].join());
            """).Should().Equal(
                "h b1 b2 f|2|b1|c1 c2|a1 a2",
                "true,true,true,true",
                "h b1 b2 direct f|c1 c2 c3|a1 a2 a3|true",
                "true,false,true,true,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/scripting.html#dom-template-content", "4.12.3")]
    public void Template_content_lives_on_the_template_prototype()
    {
        Results("""
            var template = document.createElement('template');
            out([Object.getOwnPropertyNames(HTMLTemplateElement.prototype).includes('content'),
              'content' in Element.prototype, 'content' in document.createElement('div'),
              template.content instanceof DocumentFragment, template.content === template.content].join());
            var getter = Object.getOwnPropertyDescriptor(HTMLTemplateElement.prototype, 'content').get;
            try { getter.call(document.createElement('div')); out('none'); } catch (e) { out(e.name); }
            """).Should().Equal("true,false,false,true,true", "TypeError");
    }
}
