// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class SharedHostThreadTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(20);

    private readonly BroadcastChannelHub _hub = new();
    private readonly LockRegistry _locks = new();
    private Exception? _failure;

    [SpecFact]
    [Spec("web-locks", "https://w3c.github.io/web-locks/#lock-request-queue", "2.3 Lock request queue")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#broadcasting-to-other-browsing-contexts", "9.5")]
    public void Sessions_on_two_threads_exchange_messages_and_hand_over_a_lock()
    {
        // Each session lives on its own thread for its whole life. The barrier
        // only orders setup; every wait is bounded by the deadline.
        using var ready = new Barrier(2);
        string[] holderLog = [], waiterLog = [];
        var holder = new Thread(() => holderLog = Guard(() => Run(ready, "holder done", """
            var channel = new BroadcastChannel('c');
            """, """
            navigator.locks.request('L', function () {
                log('holder granted');
                return new Promise(function (release) {
                    channel.onmessage = function (e) {
                        if (e.data === 'release') { log('holder releases'); release(); }
                        if (e.data === 'waiter granted') { log('holder done'); }
                    };
                    channel.postMessage('held');
                });
            });
            """)));
        var waiter = new Thread(() => waiterLog = Guard(() => Run(ready, "waiter granted", """
            var channel = new BroadcastChannel('c');
            channel.onmessage = function (e) {
                if (e.data !== 'held') { return; }
                navigator.locks.request('L', function () { log('waiter granted'); channel.postMessage('waiter granted'); });
                navigator.locks.query().then(function (s) { log('pending ' + s.pending.length); channel.postMessage('release'); });
            };
            """, "")));
        holder.Start();
        waiter.Start();

        holder.Join(Deadline + Deadline).Should().BeTrue();
        waiter.Join(Deadline + Deadline).Should().BeTrue();

        _failure.Should().BeNull();
        holderLog.Should().Equal("holder granted", "holder releases", "holder done");
        waiterLog.Should().Equal("pending 1", "waiter granted");
        _hub.Count.Should().Be(0);
        _locks.Snapshot(KeyOf("https://a.test/")).Held.Should().BeEmpty();
    }

    // An exception on a test thread would end the test host, so keep it for the test thread.
    private string[] Guard(Func<string[]> run)
    {
        try
        {
            return run();
        }
        catch (Exception ex)
        {
            _failure = ex;
            return [];
        }
    }

    private string[] Run(Barrier ready, string last, string setup, string start)
    {
        using var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        window.Run(setup);
        if (!ready.SignalAndWait(Deadline))
        {
            throw new TimeoutException("The other session did not start.");
        }

        window.Run(start);
        var clock = Stopwatch.StartNew();
        while (!window.Log.Contains(last) && clock.Elapsed < Deadline)
        {
            if (!window.Session.PumpOnce())
            {
                Thread.Yield();
            }
        }

        // Keep this session open until the other one has read what it sent.
        ready.SignalAndWait(Deadline);
        return window.Log;
    }

    [SpecFact]
    [Spec("web-locks", "https://w3c.github.io/web-locks/#lock-lifetime", "2.2 Lock lifetime")]
    public void A_disposed_page_leaves_no_channels_or_lock_requests_behind()
    {
        var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        window.Run("""
            var keep = [];
            for (var i = 0; i < 2000; i++) {
                keep.push(new BroadcastChannel('c' + (i % 7)));
                navigator.locks.request('L' + (i % 5), function () { return new Promise(function () {}); });
            }
            """);
        SharedHostWindow.Pump(window);
        _hub.Count.Should().Be(2000);
        _locks.Snapshot(KeyOf("https://a.test/")).Pending.Should().HaveCount(1995);

        window.Dispose();

        _hub.Count.Should().Be(0);
        var snapshot = _locks.Snapshot(KeyOf("https://a.test/"));
        snapshot.Held.Should().BeEmpty();
        snapshot.Pending.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    public void A_flooding_sender_cannot_keep_another_window_busy()
    {
        using var receiver = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var sender = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        receiver.Run("var count = 0; new BroadcastChannel('c').onmessage = function () { count++; };");
        sender.Run("var c = new BroadcastChannel('c'); for (var i = 0; i < 100000; i++) { c.postMessage(i); }");

        var rounds = 0;
        while (receiver.Session.PumpOnce() && rounds < 1_000_000)
        {
            rounds++;
        }

        receiver.Run("log(count);");
        receiver.Log.Should().Equal(BroadcastChannel.MaxPendingDeliveries.ToString(System.Globalization.CultureInfo.InvariantCulture));
        receiver.Session.PumpOnce().Should().BeFalse();
    }

    [SpecFact]
    [Spec("IndexedDB", "https://w3c.github.io/IndexedDB/#transaction-scheduling", "2.7.2 Transaction scheduling")]
    public void Readwrite_transactions_from_two_threads_never_lose_an_update()
    {
        const int Rounds = 150;
        var indexedDb = new IndexedDbStorage(new InMemoryIndexedDbStore());
        using var ready = new Barrier(2);
        const string Counter = """
            var done = 0;
            function bump(db) {
                var tx = db.transaction('s', 'readwrite'), store = tx.objectStore('s');
                var get = store.get('n');
                get.onsuccess = function () { store.put((get.result || 0) + 1, 'n'); };
                tx.oncomplete = function () {
                    done++;
                    if (done === ROUNDS) { log('finished'); } else { bump(db); }
                };
            }
            """;
        string Start(int rounds) => Counter.Replace("ROUNDS", rounds.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) + """
            var open = indexedDB.open('count', 1);
            open.onupgradeneeded = function () { open.result.createObjectStore('s'); };
            open.onsuccess = function () { bump(open.result); };
            """;

        string[] first = [], second = [];
        var a = new Thread(() => first = Guard(() => RunDb(indexedDb, ready, "finished", Start(Rounds))));
        var b = new Thread(() => second = Guard(() => RunDb(indexedDb, ready, "finished", Start(Rounds))));
        a.Start();
        b.Start();
        a.Join(Deadline + Deadline).Should().BeTrue();
        b.Join(Deadline + Deadline).Should().BeTrue();

        _failure.Should().BeNull();
        first.Should().Equal("finished");
        second.Should().Equal("finished");
        using var reader = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), indexedDb);
        reader.Run("""
            var open = indexedDB.open('count');
            open.onsuccess = function () {
                var get = open.result.transaction('s').objectStore('s').get('n');
                get.onsuccess = function () { log(get.result); };
            };
            """);
        SharedHostWindow.Pump(reader);
        reader.Log.Should().Equal((Rounds * 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [SpecFact]
    [Spec("IndexedDB", "https://w3c.github.io/IndexedDB/#opening", "5.1 Opening a database connection")]
    public void An_upgrade_on_one_thread_fires_versionchange_on_the_other_threads_page()
    {
        var indexedDb = new IndexedDbStorage(new InMemoryIndexedDbStore());
        using var opened = new Barrier(2);
        string[] holderLog = [], upgraderLog = [];
        var holder = new Thread(() => holderLog = Guard(() =>
        {
            using var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), indexedDb);
            window.Run("""
                var open = indexedDB.open('v', 1);
                open.onsuccess = function () {
                    var db = open.result;
                    log('opened ' + db.version);
                    db.onversionchange = function (e) { log('versionchange ' + e.oldVersion + '>' + e.newVersion); db.close(); };
                };
                """);
            PumpUntil(window, "opened 1");
            opened.SignalAndWait(Deadline);
            PumpUntil(window, "versionchange 1>2");
            opened.SignalAndWait(Deadline);
            return window.Log;
        }));
        var upgrader = new Thread(() => upgraderLog = Guard(() =>
        {
            using var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage(), indexedDb);
            opened.SignalAndWait(Deadline);
            window.Run("""
                var open = indexedDB.open('v', 2);
                open.onblocked = function (e) { log('blocked'); };
                open.onupgradeneeded = function (e) { log('upgrade ' + e.oldVersion + '>' + e.newVersion); };
                open.onsuccess = function () { log('success ' + open.result.version); };
                """);
            PumpUntil(window, "success 2");
            opened.SignalAndWait(Deadline);
            return window.Log;
        }));
        holder.Start();
        upgrader.Start();
        holder.Join(Deadline + Deadline).Should().BeTrue();
        upgrader.Join(Deadline + Deadline).Should().BeTrue();

        _failure.Should().BeNull();
        holderLog.Should().Equal("opened 1", "versionchange 1>2");
        upgraderLog.Should().Equal("upgrade 1>2", "success 2");
    }

    private static string[] RunDb(IndexedDbStorage indexedDb, Barrier ready, string last, string start)
    {
        using var window = new SharedHostWindow("https://a.test/", new BroadcastChannelHub(), new LockRegistry(), new WebStorage(), indexedDb);
        if (!ready.SignalAndWait(Deadline))
        {
            throw new TimeoutException("The other session did not start.");
        }

        window.Run(start);
        PumpUntil(window, last);
        ready.SignalAndWait(Deadline);
        return window.Log;
    }

    private static void PumpUntil(SharedHostWindow window, string entry)
    {
        var clock = Stopwatch.StartNew();
        while (!window.Log.Contains(entry))
        {
            if (clock.Elapsed > Deadline)
            {
                throw new TimeoutException($"'{entry}' was not logged: {string.Join(", ", window.Log)}");
            }

            if (!window.Session.PumpOnce())
            {
                Thread.Yield();
            }
        }
    }

    private static StorageKey KeyOf(string url)
    {
        var parsed = Starling.Url.UrlParser.Parse(url).Value;
        return StorageKey.For(Starling.Url.Origin.Of(parsed), parsed)!;
    }
}
