// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class StorageManagerTests
{
    private const string Spec = "storage";
    private const string Base = "https://storage.spec.whatwg.org/";

    [SpecFact]
    [Spec(Spec, Base + "#storagemanager", "4.3 The StorageManager interface")]
    public void In_memory_buckets_are_never_persistent()
    {
        using var a = new SharedHostWindow("https://a.test/", new BroadcastChannelHub(), new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            log([navigator.storage instanceof StorageManager, navigator.storage === navigator.storage,
                 Object.prototype.toString.call(navigator.storage), code(function () { new StorageManager(); }),
                 'estimate' in navigator.storage].join('|'));
            navigator.storage.persisted().then(function (v) { log('persisted ' + v); });
            navigator.storage.persist().then(function (v) { log('persist ' + v); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("true|true|[object StorageManager]|TypeError|false", "persisted false", "persist false");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-storagemanager-persisted", "4.3 persisted()")]
    public void An_opaque_origin_has_no_storage_shelf()
    {
        using var a = new SharedHostWindow("about:blank", new BroadcastChannelHub(), new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            navigator.storage.persisted().catch(function (e) { log('persisted ' + e.name); });
            navigator.storage.persist().catch(function (e) { log('persist ' + e.name); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("persisted TypeError", "persist TypeError");
    }
}
