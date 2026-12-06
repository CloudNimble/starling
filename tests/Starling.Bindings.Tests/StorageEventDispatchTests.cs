// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/webstorage.html#the-storageevent-interface", "12.2.4 The StorageEvent interface")]
public sealed class StorageEventDispatchTests
{
    private const string Listen = """
        addEventListener('storage', function (e) {
            log([e.type, e.key, e.oldValue, e.newValue, e.url, e.storageArea === localStorage, e.isTrusted, e.bubbles, e.target === window].join('|'));
        });
        """;

    [SpecFact]
    public void Local_storage_changes_reach_other_windows_with_the_same_key_but_not_the_writer()
    {
        var storage = new WebStorage();
        var hub = new BroadcastChannelHub();
        using var writer = new SharedHostWindow("https://a.test/w.html", hub, new LockRegistry(), storage, new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var reader = new SharedHostWindow("https://a.test/r.html", hub, new LockRegistry(), storage, new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var other = new SharedHostWindow("https://b.test/", hub, new LockRegistry(), storage, new IndexedDbStorage(new InMemoryIndexedDbStore()));
        writer.Run(Listen);
        reader.Run(Listen);
        other.Run(Listen);

        writer.Run("""
            localStorage.setItem('k', 'v1');
            localStorage.k = 'v2';
            localStorage.setItem('k', 'v2');
            localStorage.removeItem('k');
            localStorage.removeItem('missing');
            localStorage.setItem('a', '1');
            localStorage.clear();
            localStorage.clear();
            sessionStorage.setItem('s', '1');
            log('done');
            """);
        SharedHostWindow.Pump(writer, reader, other);

        writer.Log.Should().Equal("done");
        reader.Log.Should().Equal(
            "storage|k||v1|https://a.test/w.html|true|true|false|true",
            "storage|k|v1|v2|https://a.test/w.html|true|true|false|true",
            "storage|k|v2||https://a.test/w.html|true|true|false|true",
            "storage|a||1|https://a.test/w.html|true|true|false|true",
            "storage||||https://a.test/w.html|true|true|false|true");
        other.Log.Should().BeEmpty();
    }

    [SpecFact]
    public void A_document_without_a_storage_key_neither_sends_nor_receives_events()
    {
        var storage = new WebStorage();
        var hub = new BroadcastChannelHub();
        using var first = new SharedHostWindow("about:blank", hub, new LockRegistry(), storage, new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var second = new SharedHostWindow("about:blank", hub, new LockRegistry(), storage, new IndexedDbStorage(new InMemoryIndexedDbStore()));
        first.Run(Listen);
        second.Run(Listen);

        first.Run("localStorage.setItem('k', 'v'); log(localStorage.length);");
        second.Run("log(localStorage.length);");
        SharedHostWindow.Pump(first, second);

        first.Log.Should().Equal("1");
        second.Log.Should().Equal("0");
    }
}
