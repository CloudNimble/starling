// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using AwesomeAssertions;
using Starling.Js.Hosting;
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
        using var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage());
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
        var window = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage());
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
        using var receiver = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage());
        using var sender = new SharedHostWindow("https://a.test/", _hub, _locks, new WebStorage());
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

    private static StorageKey KeyOf(string url)
    {
        var parsed = Starling.Url.UrlParser.Parse(url).Value;
        return StorageKey.For(Starling.Url.Origin.Of(parsed), parsed)!;
    }
}
