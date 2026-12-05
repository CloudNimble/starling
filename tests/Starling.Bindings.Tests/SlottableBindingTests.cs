// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>DOM <c>Element.slot</c>, the Slottable <c>assignedSlot</c>, and
/// CSS Shadow Parts <c>Element.part</c>.</summary>
[TestClass]
public sealed class SlottableBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-element-slot", "4.9")]
    public void Slot_reflects_the_slot_attribute()
    {
        Results("""
            var e = document.createElement('div');
            out(JSON.stringify(e.slot));
            e.slot = 'x';
            out(e.getAttribute('slot'));
            e.setAttribute('slot', 'y');
            out(e.slot);
            out(typeof Object.getOwnPropertyDescriptor(Element.prototype, 'slot').set);
            """).Should().Equal("\"\"", "x", "y", "function");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-slotable-assignedslot", "4.2.2.3")]
    public void AssignedSlot_finds_the_named_slot_only_through_an_open_shadow_root()
    {
        Results("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            root.innerHTML = '<slot name=a></slot><slot></slot><slot name=a id=second></slot>';
            var named = host.appendChild(document.createElement('span'));
            named.slot = 'a';
            var text = host.appendChild(document.createTextNode('t'));
            var unmatched = host.appendChild(document.createElement('i'));
            unmatched.slot = 'zzz';
            out(named.assignedSlot === root.firstChild);
            out(text.assignedSlot === root.children[1]);
            out(unmatched.assignedSlot);
            out(document.createElement('b').assignedSlot);
            named.slot = '';
            out(named.assignedSlot === root.children[1]);
            var closedHost = document.body.appendChild(document.createElement('div'));
            closedHost.attachShadow({ mode: 'closed' }).innerHTML = '<slot></slot>';
            out(closedHost.appendChild(document.createElement('em')).assignedSlot);
            out(closedHost.appendChild(document.createTextNode('c')).assignedSlot);
            out('assignedSlot' in Text.prototype && !('assignedSlot' in Comment.prototype));
            """).Should().Equal("true", "true", "null", "null", "true", "null", "null", "true");
    }

    [SpecFact]
    [Spec("css-shadow-parts", "https://drafts.csswg.org/css-shadow-parts/#dom-element-part", "4.3")]
    public void Part_is_one_live_token_list_with_a_forwarding_setter()
    {
        Results("""
            var e = document.createElement('div');
            var list = e.part;
            out(list === e.part);
            out(list.length);
            e.setAttribute('part', 'a b');
            out(list.length + ',' + list.contains('b'));
            list.add('c');
            out(e.getAttribute('part'));
            e.part = 'x y';
            out(e.getAttribute('part') + ',' + (e.part === list) + ',' + list.value);
            out(list instanceof DOMTokenList);
            """).Should().Equal("true", "0", "2,true", "a b c", "x y,true,x y", "true");
    }
}
