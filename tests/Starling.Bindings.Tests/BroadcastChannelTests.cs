// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Js.Hosting.IndexedDb;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class BroadcastChannelTests
{
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 Broadcasting to other browsing contexts")]
    public void Messages_reach_other_same_origin_channels_with_the_same_name_but_not_the_sender()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/one.html", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var b = new SharedHostWindow("https://a.test/two.html", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var other = new SharedHostWindow("https://b.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        b.Run("""
            var bc = new BroadcastChannel('news');
            bc.onmessage = function (e) {
                log(['b', e.data.n, e.data.list.join(','), e.origin, e.constructor.name, e.isTrusted, String(e.source), e.ports.length].join(':'));
            };
            new BroadcastChannel('sports').onmessage = function () { log('wrong name'); };
            """);
        other.Run("new BroadcastChannel('news').onmessage = function () { log('wrong origin'); };");
        a.Run("""
            var sender = new BroadcastChannel('news');
            sender.onmessage = function () { log('sender'); };
            var sibling = new BroadcastChannel('news');
            sibling.addEventListener('message', function (e) { log('sibling:' + e.data.n); });
            var payload = { n: 1, list: [1, 2] };
            sender.postMessage(payload);
            payload.n = 2;
            sender.postMessage(payload);
            log('sent');
            """);

        SharedHostWindow.Pump(a, b, other);

        a.Log.Should().Equal("sent", "sibling:1", "sibling:2");
        b.Log.Should().Equal("b:1:1,2:https://a.test:MessageEvent:true:null:0", "b:2:1,2:https://a.test:MessageEvent:true:null:0");
        other.Log.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    public void Each_receiver_gets_its_own_copy_of_the_data()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var b = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var c = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        b.Run("new BroadcastChannel('c').onmessage = function (e) { e.data[0] = 99; log(e.data[0]); };");
        c.Run("new BroadcastChannel('c').onmessage = function (e) { log(e.data[0] + ':' + (e.data instanceof Uint8Array)); };");
        a.Run("var bytes = new Uint8Array([7]); new BroadcastChannel('c').postMessage(bytes); bytes[0] = 1;");

        SharedHostWindow.Pump(a, b, c);

        b.Log.Should().Equal("99");
        c.Log.Should().Equal("7:true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    public void A_frame_window_exchanges_messages_with_its_parent()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            var inFrame = new child.BroadcastChannel('c');
            inFrame.onmessage = function (e) {
                log('frame got ' + e.data.n + ':' + (e.data instanceof child.Object) + ':' + e.origin);
                inFrame.postMessage('pong');
            };
            var outer = new BroadcastChannel('c');
            outer.onmessage = function (e) { log('top got ' + e.data); };
            outer.postMessage({ n: 1 });
            """);

        SharedHostWindow.Pump(a);

        // An about:blank frame stores under its creator's origin.
        a.Log.Should().Equal("frame got 1:true:https://a.test", "top got pong");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-close", "9.5 close()")]
    public void A_closed_channel_rejects_posts_and_receives_nothing()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            var receiver = new BroadcastChannel('c');
            receiver.onmessage = function (e) { log('got:' + e.data); };
            var sender = new BroadcastChannel('c');
            sender.postMessage('queued');
            receiver.close();
            receiver.close();
            sender.postMessage('after');
            sender.close();
            try { sender.postMessage('x'); } catch (e) { log(e.name + ':' + (e instanceof DOMException)); }
            try { new BroadcastChannel('c').postMessage(function () {}); } catch (e) { log(e.name); }
            """);

        SharedHostWindow.Pump(a);

        a.Log.Should().Equal("InvalidStateError:true", "DataCloneError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#broadcastchannel", "9.5 BroadcastChannel interface")]
    public void Interface_follows_web_idl()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        a.Run("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            var bc = new BroadcastChannel(42);
            log([bc.name, bc instanceof EventTarget, Object.prototype.toString.call(bc), BroadcastChannel.length,
                 err(() => BroadcastChannel('x')), err(() => new BroadcastChannel()),
                 err(() => BroadcastChannel.prototype.close.call({})), String(bc.onmessage), String(bc.onmessageerror),
                 'onmessage' in BroadcastChannel.prototype].join('|'));
            """);

        a.Log.Should().Equal("42|true|[object BroadcastChannel]|1|TypeError|TypeError|TypeError|null|null|true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#broadcasting-to-other-browsing-contexts", "9.5 garbage collection")]
    public void Disposing_a_session_closes_its_channels()
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        var b = new SharedHostWindow("https://a.test/", hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        b.Run("new BroadcastChannel('c').onmessage = function () { log('late'); };");
        a.Run("var bc = new BroadcastChannel('c');");
        hub.Count.Should().Be(2);

        b.Dispose();
        a.Run("bc.postMessage(1);");
        SharedHostWindow.Pump(a, b);

        hub.Count.Should().Be(1);
        b.Log.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    [DataRow("file:///tmp/a.html", "file:///tmp/a.html")]
    [DataRow("data:text/html,a", "data:text/html,a")]
    public void Opaque_origin_windows_do_not_share_a_channel(string first, string second)
    {
        var hub = new BroadcastChannelHub();
        using var a = new SharedHostWindow(first, hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        using var b = new SharedHostWindow(second, hub, new LockRegistry(), new WebStorage(), new IndexedDbStorage(new InMemoryIndexedDbStore()));
        b.Run("new BroadcastChannel('c').onmessage = function (e) { log('got ' + e.data); };");
        a.Run("var own = new BroadcastChannel('c'); own.onmessage = function (e) { log('own ' + e.data); }; new BroadcastChannel('c').postMessage(1);");

        SharedHostWindow.Pump(a, b);

        a.Log.Should().Equal("own 1");
        b.Log.Should().BeEmpty();
    }
}
