// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Live HTMLCollections reuse one snapshot until the document changes.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#interface-htmlcollection", "4.2.10.2")]
public sealed class HtmlCollectionCacheTests
{
    private static (string[] Log, TimeSpan Elapsed) Timed(string script)
    {
        var watch = Stopwatch.StartNew();
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return ([.. page.Log.Select(Uri.UnescapeDataString)], watch.Elapsed);
    }

    private const string FiftyThousand = """
        var root = document.body.appendChild(document.createElement('div'));
        for (var i = 0; i < 50000; i++) {
          var e = root.appendChild(document.createElement('i'));
          e.id = 'e' + i;
        }
        """;

    [SpecFact]
    public void Indexed_and_length_loops_over_a_large_collection_reuse_one_snapshot()
    {
        var (log, elapsed) = Timed(FiftyThousand + """
            var c = document.getElementsByTagName('i');
            var seen = 0;
            for (var j = 0; j < c.length; j++) { if (c[j].localName === 'i') { seen++; } }
            var kids = root.children, count = 0;
            for (var k = 0; k < kids.length; k++) { count += kids.item(k) ? 1 : 0; }
            out(seen + ',' + count);
            """);
        log.Should().Equal("50000,50000");
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [SpecFact]
    public void Named_lookups_over_a_large_collection_reuse_one_index()
    {
        var (log, elapsed) = Timed(FiftyThousand + """
            var c = document.getElementsByTagName('i');
            var found = 0;
            for (var j = 0; j < 50000; j += 1) { if (c.namedItem('e' + j) && c['e' + j]) { found++; } }
            out(found);
            """);
        log.Should().Equal("50000");
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [SpecFact]
    public void A_cached_collection_sees_every_change()
    {
        Timed("""
            document.body.innerHTML = '<p id=a name=n></p><p id=b></p>';
            var c = document.getElementsByTagName('p');
            var forms = document.forms;
            out([c.length, c[1].id, c.namedItem('n').id].join());
            c[0].remove();
            out([c.length, c[0].id, c.namedItem('n')].join());
            c[0].setAttribute('name', 'm');
            c[0].id = 'z';
            out([c.namedItem('m').id, c.namedItem('z').id, c.b].join());
            document.body.append(document.createElement('form'));
            out(forms.length);
            var other = document.implementation.createHTMLDocument('');
            var html = other.documentElement;
            var all = other.getElementsByTagName('html');
            out(all.length);
            html.remove();
            out(all.length);
            other.append(html);
            out(all.length);
            """).Log.Should().Equal("2,b,a", "1,b,", "z,z,", "1", "1", "0", "1");
    }
}
