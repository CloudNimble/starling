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
    [Spec("html", "https://html.spec.whatwg.org/multipage/nav-history-apis.html#the-window-object", "7.2.2")]
    public void A_script_cannot_redefine_or_delete_the_window_unforgeables()
    {
        Results("""
            var shape = n => {
              var d = Object.getOwnPropertyDescriptor(window, n);
              return d ? [typeof d.get, typeof d.set, d.enumerable, d.configurable].join(' ') : 'none';
            };
            out(['window', 'document', 'location', 'top'].map(shape).join('|'));
            var tries = [];
            var attempt = (name, f) => { try { f(); tries.push(name + ':ok'); } catch (e) { tries.push(name + ':' + e.name); } };
            attempt('location', () => Object.defineProperty(window, 'location', { value: 1 }));
            attempt('top', () => Object.defineProperty(window, 'top', { get() { return 1; } }));
            attempt('document', () => { 'use strict'; delete window.document; });
            window.top = 5;
            out(tries.join() + '|' + [delete window.window, window.window === window, top === window, typeof document.title, location.href].join());
            location = '#moved';
            out(location.hash);
            """).Should().Equal(
                "function undefined true false|function undefined true false|function function true false|function undefined true false",
                "location:TypeError,top:TypeError,document:TypeError|false,true,true,string,https://example.test/app/index.html",
                "#moved");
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
