// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class PromiseOperationTests
{
    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations", "3.7.6 Operations")]
    public void Promise_operations_reject_a_bad_receiver_or_missing_arguments_instead_of_throwing()
    {
        using var a = new SharedHostWindow("https://a.test/", new BroadcastChannelHub(), new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            var cases = [
                ['locks.request receiver', function () { return LockManager.prototype.request.call({}, 'L', function () {}); }],
                ['locks.request arguments', function () { return navigator.locks.request(); }],
                ['locks.query receiver', function () { return LockManager.prototype.query.call(1); }],
                ['storage.persisted receiver', function () { return StorageManager.prototype.persisted.call(null); }],
                ['clipboard.writeText arguments', function () { return navigator.clipboard.writeText(); }],
                ['clipboard.readText receiver', function () { return Clipboard.prototype.readText.call({}); }],
                ['indexedDB.databases receiver', function () { return IDBFactory.prototype.databases.call({}); }]
            ];
            var pending = [];
            cases.forEach(function (c) {
                var result;
                try { result = c[1](); } catch (e) { log(c[0] + ' threw ' + e.name); return; }
                if (!(result instanceof Promise)) { log(c[0] + ' returned ' + typeof result); return; }
                pending.push(result.then(function () { return c[0] + ' fulfilled'; }, function (e) { return c[0] + ' rejected ' + e.name; }));
            });
            Promise.all(pending).then(function (lines) { lines.forEach(function (l) { log(l); }); });
            """);
        SharedHostWindow.Pump(a);

        a.Log.Should().Equal(
            "locks.request receiver rejected TypeError",
            "locks.request arguments rejected TypeError",
            "locks.query receiver rejected TypeError",
            "storage.persisted receiver rejected TypeError",
            "clipboard.writeText arguments rejected TypeError",
            "clipboard.readText receiver rejected TypeError",
            "indexedDB.databases receiver rejected TypeError");
    }
}
