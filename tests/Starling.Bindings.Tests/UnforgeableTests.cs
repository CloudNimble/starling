// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL [LegacyUnforgeable]: the member is an own, non-configurable property of each instance.</summary>
[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#LegacyUnforgeable", "3.3.11")]
public sealed class UnforgeableTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-event-istrusted", "2.2")]
    public void A_script_cannot_make_an_event_report_trusted()
    {
        Results("""
            var shape = (o, n) => {
              var d = Object.getOwnPropertyDescriptor(o, n);
              return d ? [typeof d.get, d.enumerable, d.configurable].join(' ') : 'none';
            };
            var ev = new MouseEvent('click');
            out([shape(ev, 'isTrusted'), shape(Event.prototype, 'isTrusted')].join('|'));
            try { Object.defineProperty(Event.prototype, 'isTrusted', { get() { return true; } }); } catch (e) { }
            var redefined = 'none';
            try { Object.defineProperty(ev, 'isTrusted', { get() { return true; } }); } catch (e) { redefined = e.name; }
            var derived = 'none';
            try { derived = Object.create(ev).isTrusted; } catch (e) { derived = e.name; }
            var trusted = null;
            document.body.addEventListener('click', e => { trusted = e.isTrusted; });
            document.body.dispatchEvent(new Event('click'));
            out([ev.isTrusted, new Event('x').isTrusted, redefined, derived, trusted].join());
            """).Should().Equal("function true false|none", "false,false,TypeError,TypeError,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-location", "3.1.3")]
    public void Document_location_is_an_own_property_of_each_document()
    {
        Results("""
            var d = Object.getOwnPropertyDescriptor(document, 'location');
            var other = document.implementation.createHTMLDocument('');
            out([typeof d.get, typeof d.set, d.configurable, 'location' in Document.prototype,
              document.location === location, Object.getOwnPropertyDescriptor(other, 'location').configurable, other.location].join());
            var own = (o, names) => names.map(n => { var d = Object.getOwnPropertyDescriptor(o, n); return d ? String(d.configurable) : 'none'; }).join(' ');
            out(own(location, ['href', 'origin', 'protocol', 'host', 'hostname', 'port', 'pathname', 'search', 'hash', 'assign', 'replace', 'reload', 'ancestorOrigins']));
            """).Should().Equal("function,function,false,false,true,false,",
                "false false false false false false false false false false false false false");
    }
}
