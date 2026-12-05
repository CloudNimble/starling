// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Inserting at the bottom of a deep chain costs the same at every depth.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "4.2.3")]
public sealed class DeepTreeTimingTests
{
    private static (string[] Log, TimeSpan Elapsed) Timed(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(String(value)); }");
        var watch = Stopwatch.StartNew();
        page.Run(script);
        var elapsed = watch.Elapsed;
        page.Errors.Should().BeEmpty();
        return ([.. page.Log], elapsed);
    }

    [SpecFact]
    public void A_deep_chain_builds_in_linear_time_in_a_document()
    {
        var (log, elapsed) = Timed("""
            var node = document.body;
            for (var i = 0; i < 20000; i++) { node = node.appendChild(document.createElement('div')); }
            var depth = 0;
            for (var n = node; n !== document; n = n.parentNode) { depth++; }
            out(depth);
            """);
        log.Should().Equal("20002");
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(4));
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#assign-slotables-for-a-tree", "4.2.2.4")]
    public void A_deep_chain_builds_in_linear_time_in_a_shadow_tree_with_slots()
    {
        var (log, elapsed) = Timed("""
            var host = document.body.appendChild(document.createElement('div'));
            host.appendChild(document.createElement('span'));
            var root = host.attachShadow({ mode: 'open' });
            var slot = root.appendChild(document.createElement('slot'));
            var changes = 0;
            slot.addEventListener('slotchange', () => changes++);
            var node = root;
            for (var i = 0; i < 20000; i++) { node = node.appendChild(document.createElement('div')); }
            node.appendChild(document.createElement('slot')).name = 'deep';
            out(slot.assignedNodes().length + ',' + node.getRootNode().host.localName);
            """);
        log.Should().Equal("1,div");
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(4));
    }
}
