// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class StorageAndTextEventTests
{
    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webstorage.html#the-storageevent-interface", "12.2.4 StorageEvent")]
    public void StorageEvent_constructor_reads_its_init_dictionary()
    {
        Run("""
            var e = new StorageEvent('storage');
            log([e.key, e.oldValue, e.newValue, JSON.stringify(e.url), e.storageArea, e instanceof Event].join('|'));
            var f = new StorageEvent('storage', { key: 'k', oldValue: 'o', newValue: 'n', url: 'https://a.test/', storageArea: localStorage, bubbles: true });
            log([f.key, f.oldValue, f.newValue, f.url, f.storageArea === localStorage, f.bubbles].join('|'));
            log(code(function () { new StorageEvent('s', { storageArea: {} }); }) + ' ' + code(function () { StorageEvent('s'); }) + ' ' + code(function () { new StorageEvent(); }));
            log(new StorageEvent('s', { key: null, url: 'u' }).key + ' ' + Object.prototype.toString.call(f));
            """).Should().Equal("|||\"\"||true", "k|o|n|https://a.test/|true|true", "TypeError TypeError TypeError", "null [object StorageEvent]");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webstorage.html#dom-storageevent-initstorageevent", "12.2.4 initStorageEvent")]
    public void InitStorageEvent_sets_every_member_unless_dispatching()
    {
        Run("""
            var e = document.createEvent('StorageEvent');
            log(e instanceof StorageEvent);
            e.initStorageEvent('change', true, true, 'k', null, 'v', 'https://b.test/', sessionStorage);
            log([e.type, e.bubbles, e.cancelable, e.key, e.oldValue, e.newValue, e.url, e.storageArea === sessionStorage].join('|'));
            document.addEventListener('change', function () { e.initStorageEvent('other'); log(e.type + ' ' + e.key); });
            document.dispatchEvent(e);
            e.initStorageEvent('again');
            log([e.type, e.key, e.newValue, JSON.stringify(e.url), e.storageArea].join('|'));
            """).Should().Equal("true", "change|true|true|k||v|https://b.test/|true", "change k", "again|||\"\"|");
    }

    [SpecFact]
    [Spec("uievents", "https://w3c.github.io/uievents/#legacy-textevent-events", "B.2 TextEvent")]
    public void TextEvent_comes_only_from_createEvent_and_initTextEvent_sets_data()
    {
        Run("""
            log(code(function () { new TextEvent('textInput'); }) + ' ' + (TextEvent.prototype instanceof UIEvent));
            var e = document.createEvent('TextEvent');
            log((e instanceof TextEvent) + ' ' + JSON.stringify(e.data));
            e.initTextEvent('textInput', true, false, window, 'hi');
            log([e.type, e.bubbles, e.view === window, e.data].join('|'));
            e.initTextEvent('t');
            log(e.data + ' ' + e.view);
            log(code(function () { e.initTextEvent('t', false, false, {}); }));
            """).Should().Equal("TypeError true", "true \"\"", "textInput|true|true|hi", "undefined null", "TypeError");
    }
}
