// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#signal-a-slot-change", "4.2.2.5")]
public sealed class SlotChangeTests
{
    // Each step runs in its own task, so every microtask checkpoint between
    // steps has fired the slotchange events of the step before.
    private static string[] Run(string setup, params string[] steps)
    {
        using var page = new SessionPage();
        page.Run("""
            var events = [];
            function watch(slot, label) { slot.addEventListener('slotchange', function (e) { events.push(label + ':' + (e.target === slot && e.isTrusted) + ':' + e.bubbles + ':' + e.composed); }); }
            function flush() { var out = events.join(' ') || '-'; events = []; log(out); }
            """ + setup);
        foreach (var step in steps)
        {
            page.Run(step);
            page.Run("flush();");
        }

        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    public void Named_assignment_changes_fire_once_per_slot_per_checkpoint()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            var a = root.appendChild(document.createElement('slot'));
            var b = root.appendChild(document.createElement('slot'));
            b.name = 'b';
            watch(a, 'a'); watch(b, 'b');
            var seen = [];
            root.addEventListener('slotchange', function (e) { seen.push(e.target.name || 'default'); });
            """,
            "host.appendChild(document.createElement('span')); host.appendChild(document.createTextNode('t'));",
            "var x = host.appendChild(document.createElement('i')); x.slot = 'b';",
            "x.slot = 'none';",
            "host.appendChild(document.createComment('c'));",
            "var y = host.appendChild(document.createElement('u')); y.remove();",
            "b.name = 'none';",
            "log(seen.join());")
            .Should().Equal("a:true:true:false", "a:true:true:false b:true:true:false", "b:true:true:false", "-", "a:true:true:false", "b:true:true:false",
                "default,default,b,b,default,none", "-");
    }

    [SpecFact]
    public void Inserting_and_removing_slots_signals_the_slots_whose_nodes_change()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            host.appendChild(document.createElement('p'));
            var root = host.attachShadow({ mode: 'open' });
            var first = document.createElement('slot');
            var second = document.createElement('slot');
            watch(first, 'first'); watch(second, 'second');
            """,
            "root.appendChild(second);",
            "root.insertBefore(first, second);",
            "first.remove();",
            "var wrapper = root.appendChild(document.createElement('div')); wrapper.appendChild(first);",
            "wrapper.remove();")
            .Should().Equal("second:true:true:false", "first:true:true:false second:true:true:false", "second:true:true:false first:true:true:false", "-", "-");
    }

    [SpecFact]
    public void Fallback_content_changes_signal_a_slot_with_no_assigned_nodes()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            var slot = root.appendChild(document.createElement('slot'));
            watch(slot, 'slot');
            """,
            "slot.appendChild(document.createTextNode('fallback'));",
            "slot.firstChild.remove();",
            "host.appendChild(document.createElement('b'));",
            "slot.appendChild(document.createTextNode('hidden fallback'));")
            .Should().Equal("slot:true:true:false", "slot:true:true:false", "slot:true:true:false", "-");
    }

    [SpecFact]
    public void A_slot_at_the_bottom_of_a_deep_subtree_is_found_without_recursion()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            host.appendChild(document.createElement('p'));
            var root = host.attachShadow({ mode: 'open' });
            var deep = document.createElement('div');
            var node = deep;
            for (var i = 0; i < 5000; i++) { node = node.appendChild(document.createElement('div')); }
            var slot = node.appendChild(document.createElement('slot'));
            watch(slot, 'deep');
            """,
            "root.appendChild(deep);",
            "deep.remove();")
            .Should().Equal("deep:true:true:false", "deep:true:true:false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/scripting.html#dom-slot-assign", "4.12.4")]
    public void Manual_assignment_signals_the_old_and_new_slot()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open', slotAssignment: 'manual' });
            var one = root.appendChild(document.createElement('slot'));
            var two = root.appendChild(document.createElement('slot'));
            var child = host.appendChild(document.createElement('span'));
            watch(one, 'one'); watch(two, 'two');
            """,
            "one.assign(child);",
            "two.assign(child);",
            "two.assign(child);",
            "child.remove();")
            .Should().Equal("one:true:true:false", "one:true:true:false two:true:true:false", "-", "two:true:true:false");
    }
}
