// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class SlotBindingTests
{
    private const string Html = "https://html.spec.whatwg.org/multipage/scripting.html";
    private const string Dom = "https://dom.spec.whatwg.org/";

    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            function ids(list) { return Array.prototype.map.call(list, function (n) { return n.nodeType === 3 ? '"' + n.data + '"' : n.id; }).join(','); }
            function host(mode, slotAssignment) {
              var h = document.createElement('div');
              document.body.appendChild(h);
              return { host: h, root: h.attachShadow({ mode: mode, slotAssignment: slotAssignment || 'named' }) };
            }
            """ + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("html", Html + "#dom-slot-assignednodes", "4.12.4 assignedNodes")]
    public void Named_slots_report_assigned_nodes_and_elements()
    {
        Run("""
            var t = host('open');
            t.host.innerHTML = '<span id=a slot=x></span>text<b id=b></b><i id=c slot=y></i>';
            t.root.innerHTML = '<slot id=sx name=x></slot><slot id=sd></slot>';
            var sx = t.root.getElementById('sx'), sd = t.root.getElementById('sd');
            log(ids(sx.assignedNodes()) + ' | ' + ids(sd.assignedNodes()) + ' | ' + ids(sd.assignedElements()));
            log(Array.isArray(sd.assignedNodes()) + ' ' + (sx.assignedNodes() !== sx.assignedNodes()));
            var loose = document.createElement('slot');
            loose.appendChild(document.createElement('p'));
            log(loose.assignedNodes().length + ' ' + loose.assignedNodes({ flatten: true }).length);
            """).Should().Equal("a | \"text\",b | b", "true true", "0 0");
    }

    [SpecFact]
    [Spec("dom", Dom + "#find-flattened-slotables", "4.2.2.3 find flattened slottables")]
    public void Flatten_replaces_nested_slots_and_uses_fallback_content()
    {
        Run("""
            var outer = host('open');
            outer.host.innerHTML = '<p id=p1></p>';
            var inner = document.createElement('div');
            outer.root.appendChild(inner);
            outer.root.appendChild(document.createElement('slot')).id = 'outerSlot';
            var innerRoot = inner.attachShadow({ mode: 'open' });
            var passThrough = document.createElement('slot');
            passThrough.id = 'pass';
            inner.appendChild(passThrough);
            var innerSlot = document.createElement('slot');
            innerSlot.id = 'innerSlot';
            innerRoot.appendChild(innerSlot);
            log(ids(innerSlot.assignedNodes()) + ' | ' + ids(innerSlot.assignedNodes({ flatten: true })));
            var fallback = host('open');
            fallback.root.innerHTML = '<slot id=f><em id=e1></em>x<!--c--><em id=e2></em></slot>';
            var f = fallback.root.getElementById('f');
            log(f.assignedNodes().length + ' | ' + ids(f.assignedNodes({ flatten: true })) + ' | ' + ids(f.assignedElements({ flatten: true })));
            """).Should().Equal("pass | p1", "0 | e1,\"x\",e2 | e1,e2");
    }

    [SpecFact]
    [Spec("dom", Dom + "#find-flattened-slotables", "4.2.2.3 find flattened slottables")]
    public void Flatten_handles_deeply_nested_fallback_slots()
    {
        Run("""
            var t = host('open');
            var parent = t.root;
            for (var i = 0; i < 5000; i++) {
              parent = parent.appendChild(document.createElement('slot'));
            }
            parent.appendChild(document.createElement('b')).id = 'leaf';
            log(ids(t.root.firstChild.assignedNodes({ flatten: true })));
            """).Should().Equal("leaf");
    }

    [SpecFact]
    [Spec("dom", Dom + "#dom-slotable-assignedslot", "4.2.2.2 assignedSlot")]
    public void AssignedSlot_is_null_for_closed_roots()
    {
        Run("""
            var open = host('open');
            open.host.innerHTML = '<span id=a></span>t';
            open.root.innerHTML = '<slot id=s></slot>';
            log(open.host.firstChild.assignedSlot.id + ' ' + open.host.lastChild.assignedSlot.id);
            var shut = host('closed');
            shut.host.innerHTML = '<span></span>';
            shut.root.innerHTML = '<slot></slot>';
            log(shut.host.firstChild.assignedSlot + ' ' + document.body.assignedSlot);
            """).Should().Equal("s s", "null null");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-slot-assign", "4.12.4 assign")]
    public void Assign_sets_manual_assignments_for_children_of_the_host()
    {
        Run("""
            var t = host('open', 'manual');
            t.host.innerHTML = '<span id=a slot=x></span><span id=b></span>';
            t.root.innerHTML = '<slot id=s1 name=x></slot><slot id=s2></slot>';
            var a = t.host.querySelector('#a'), b = t.host.querySelector('#b');
            var s1 = t.root.getElementById('s1'), s2 = t.root.getElementById('s2');
            log(s1.assignedNodes().length + ' ' + a.assignedSlot);
            s1.assign(b, a, b);
            log(ids(s1.assignedNodes()) + ' ' + a.assignedSlot.id);
            s2.assign(a);
            log(ids(s1.assignedNodes()) + ' | ' + ids(s2.assignedNodes()));
            var stranger = document.createElement('i');
            s2.assign(stranger, a);
            log(ids(s2.assignedNodes()));
            s2.assign();
            log(s2.assignedNodes().length + ' ' + a.assignedSlot);
            log(code(function () { s1.assign(document.createComment('x')); }));
            """).Should().Equal("0 null", "b,a s1", "b | a", "a", "0 null", "TypeError");
    }

    [SpecFact]
    [Spec("dom", Dom + "#dom-element-slot", "4.9 Element slot")]
    public void Slot_attribute_moves_an_element_between_named_slots()
    {
        Run("""
            var t = host('open');
            t.host.innerHTML = '<span id=a></span>';
            t.root.innerHTML = '<slot id=d></slot><slot id=n name=n></slot>';
            var a = t.host.firstChild;
            log(JSON.stringify(a.slot) + ' ' + a.assignedSlot.id);
            a.slot = 'n';
            log(a.getAttribute('slot') + ' ' + a.assignedSlot.id);
            """).Should().Equal("\"\" d", "n n");
    }

    [SpecFact]
    [Spec("css-shadow", "https://drafts.csswg.org/css-shadow-parts/#idl", "4.1 part")]
    public void Part_is_a_live_token_list_of_the_part_attribute()
    {
        Run("""
            var e = document.createElement('div');
            var part = e.part;
            log((part === e.part) + ' ' + (part instanceof DOMTokenList) + ' ' + part.length);
            part.add('label');
            e.part = 'a b';
            log(e.getAttribute('part') + ' ' + part.length + ' ' + part.contains('b'));
            """).Should().Equal("true true 0", "a b 2 true");
    }
}
