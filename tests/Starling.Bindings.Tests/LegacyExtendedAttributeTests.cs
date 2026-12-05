// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL <c>[Unscopable]</c> and <c>[LegacyLenientSetter]</c>.</summary>
[TestClass]
public sealed class LegacyExtendedAttributeTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n"
            + "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#Unscopable", "3.3.29")]
    public void Prototypes_list_their_unscopable_members()
    {
        Results("""
            function describe(proto) {
              var d = Object.getOwnPropertyDescriptor(proto, Symbol.unscopables);
              if (!d) { return 'none'; }
              var o = d.value;
              return [Object.getPrototypeOf(o) === null, d.writable, d.enumerable, d.configurable,
                Object.keys(o).sort().join(' '), Object.getOwnPropertyDescriptor(o, 'remove' in o ? 'remove' : 'append').writable].join();
            }
            out(describe(Element.prototype));
            out(describe(Document.prototype));
            out(describe(DocumentFragment.prototype));
            out(describe(CharacterData.prototype));
            out(describe(DocumentType.prototype));
            out(describe(Node.prototype));
            var el = document.body.appendChild(document.createElement('div'));
            var remove = 'outer', append = 'outer', slot = 'outer', id = 'outer';
            with (el) { out([remove, append, slot, id === el.id].join()); }
            """).Should().Equal(
                "true,false,false,true,after append before prepend remove replaceChildren replaceWith slot,true",
                "true,false,false,true,append fullscreen prepend replaceChildren,true",
                "true,false,false,true,append prepend replaceChildren,true",
                "true,false,false,true,after before remove replaceWith,true",
                "true,false,false,true,after before remove replaceWith,true",
                "none",
                "outer,outer,outer,true");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#LegacyLenientSetter", "3.3.11")]
    public void Lenient_setters_check_the_receiver_and_ignore_the_value()
    {
        Results("""
            var names = ['fullscreenEnabled', 'fullscreen', 'fullscreenElement'];
            out(names.map(n => {
              var d = Object.getOwnPropertyDescriptor(Document.prototype, n);
              return typeof d.set + ':' + d.set.length + ':' + d.set.name;
            }).join());
            var before = names.map(n => document[n]).join();
            names.forEach(n => { document[n] = 'changed'; });
            out(names.map(n => document[n]).join() === before);
            out(names.map(n => Object.prototype.hasOwnProperty.call(document, n)).join());
            var set = Object.getOwnPropertyDescriptor(Document.prototype, 'fullscreen').set;
            out(err(() => set.call({}, true)) + ',' + err(() => set.call(document, true)));
            var shadowSet = Object.getOwnPropertyDescriptor(ShadowRoot.prototype, 'fullscreenElement').set;
            out(typeof shadowSet);
            """).Should().Equal(
                "function:1:set fullscreenEnabled,function:1:set fullscreen,function:1:set fullscreenElement",
                "true",
                "false,false,false",
                "TypeError,none",
                "function");
    }
}
