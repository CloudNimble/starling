// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Same-window messaging: <c>MessageChannel</c>, <c>MessagePort</c> and
/// <c>window.postMessage</c>. Messages are cloned and delivered as tasks.
/// </summary>
[TestClass]
public sealed class MessagingTests
{
    private const string ChannelUrl = "https://html.spec.whatwg.org/multipage/web-messaging.html#message-channels";
    private const string ChannelSection = "9.4.2 Message channels";
    private const string PortUrl = "https://html.spec.whatwg.org/multipage/web-messaging.html#message-ports";
    private const string PortSection = "9.4.3 Message ports";
    private const string WindowUrl = "https://html.spec.whatwg.org/multipage/web-messaging.html#posting-messages";
    private const string WindowSection = "9.4.1 Posting messages";

    [SpecFact]
    [Spec("html", PortUrl, PortSection)]
    public void Port_message_is_a_cloned_task_delivered_after_microtasks()
    {
        using var page = new SessionPage();
        page.Run("""
            var channel = new MessageChannel();
            var sent = { n: 1, list: [1, 2] };
            channel.port2.onmessage = function (e) {
                log(['message', e instanceof MessageEvent, e.data !== sent, e.data.n, e.data.list.join(','),
                     e.origin === '', e.source === null, e.ports.length, e.target === channel.port2].join('|'));
            };
            channel.port1.postMessage(sent);
            sent.n = 2;
            Promise.resolve().then(function () { log('microtask'); });
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("sync", "microtask", "message|true|true|1|1,2|true|true|0|true");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object", "3.7.1 Interface object")]
    public void MessageChannel_requires_new_and_gives_a_subclass_instance_its_prototype()
    {
        using var page = new SessionPage();
        page.Run("""
            class Channel extends MessageChannel { }
            var made = new Channel();
            var called = 'none';
            try { MessageChannel(); } catch (e) { called = e.constructor.name; }
            log([made instanceof Channel, made instanceof MessageChannel, made.port1 instanceof MessagePort, called].join('|'));
            """);

        page.Log.Should().Equal("true|true|true|TypeError");
    }

    [SpecFact]
    [Spec("html", PortUrl, PortSection)]
    public void AddEventListener_queues_messages_until_start()
    {
        using var page = new SessionPage();
        page.Run("""
            var channel = new MessageChannel();
            channel.port1.addEventListener('message', function (e) { log(e.data); });
            channel.port2.postMessage('a');
            channel.port2.postMessage('b');
            globalThis.channel = channel;
            """);
        page.PumpUntilIdle();
        page.Log.Should().BeEmpty();

        page.Run("channel.port1.start();");
        page.PumpUntilIdle();

        page.Log.Should().Equal("a", "b");
    }

    [SpecFact]
    [Spec("html", PortUrl, PortSection)]
    public void A_closed_port_neither_sends_nor_receives()
    {
        using var page = new SessionPage();
        page.Run("""
            var a = new MessageChannel(), b = new MessageChannel();
            a.port2.onmessage = function (e) { log('a ' + e.data); };
            b.port2.onmessage = function (e) { log('b ' + e.data); };
            a.port1.close();
            a.port1.postMessage('from closed');
            b.port1.postMessage('to closed');
            b.port2.close();
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("sync");
    }

    [SpecFact]
    [Spec("html", PortUrl, PortSection)]
    public void Transferred_ports_arrive_in_the_event_and_an_uncloneable_message_throws()
    {
        using var page = new SessionPage();
        page.Run("""
            var outer = new MessageChannel(), inner = new MessageChannel();
            outer.port2.onmessage = function (e) {
                log([e.ports.length, e.ports[0] !== inner.port2, e.ports[0] instanceof MessagePort, Object.isFrozen(e.ports)].join('|'));
                e.ports[0].onmessage = function (m) { log('inner ' + m.data); };
            };
            outer.port1.postMessage('hello', [inner.port2]);
            inner.port1.postMessage('ping');
            try { outer.port1.postMessage(function () {}); log('no throw'); } catch (e) { log(e.name); }
            try { outer.port1.postMessage(1, [outer.port1]); log('no throw'); } catch (e) { log(e.name); }
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("DataCloneError", "DataCloneError", "1|true|true|true", "inner ping");
    }

    [SpecFact]
    [Spec("html", WindowUrl, WindowSection)]
    public void Window_postMessage_delivers_a_MessageEvent_from_this_window()
    {
        using var page = new SessionPage();
        page.Run("""
            var count = 0;
            addEventListener('message', function (e) {
                log([e.data.v, e.origin, e.source === window, e.ports.length, e instanceof MessageEvent].join('|'));
            });
            postMessage({ v: 'star' }, '*');
            postMessage({ v: 'slash' }, '/');
            postMessage({ v: 'options' }, { targetOrigin: 'https://example.test' });
            postMessage({ v: 'other' }, 'https://other.test');
            try { postMessage('x', 'not a url'); log('no throw'); } catch (e) { log(e.name); }
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "SyntaxError",
            "sync",
            "star|https://example.test|true|0|true",
            "slash|https://example.test|true|0|true",
            "options|https://example.test|true|0|true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/comms.html#the-messageevent-interface", "9.2 The MessageEvent interface")]
    public void MessageEvent_constructor_reads_its_init_dictionary()
    {
        using var page = new SessionPage();
        page.Run("""
            var channel = new MessageChannel();
            var data = {};
            var e = new MessageEvent('message', { data: data, origin: 'o', lastEventId: 'id', source: channel.port1, ports: [channel.port2] });
            log([e.data === data, e.origin, e.lastEventId, e.source === channel.port1, e.ports[0] === channel.port2, e.ports === e.ports].join('|'));
            var empty = new MessageEvent('message');
            log([empty.data, empty.origin === '', empty.source, empty.ports.length].join('|'));
            try { new MessageEvent('message', { ports: [{}] }); log('no throw'); } catch (err) { log(err.constructor.name); }
            """);

        page.Log.Should().Equal("true|o|id|true|true|true", "|true||0", "TypeError");
    }

    [SpecFact]
    [Spec("html", ChannelUrl, ChannelSection)]
    public void A_ping_pong_channel_drains_message_tasks_in_order_with_timers()
    {
        using var page = new SessionPage();
        page.Run("""
            var channel = new MessageChannel(), n = 0;
            channel.port1.onmessage = function () { log('m' + n); if (++n < 3) { channel.port2.postMessage(null); } };
            setTimeout(function () { log('timer'); }, 0);
            channel.port2.postMessage(null);
            """);
        page.PumpUntilIdle();

        page.Log.Should().HaveCount(4).And.Contain(["m0", "m1", "m2", "timer"]);
        page.Log.Where(entry => entry.StartsWith('m')).Should().Equal("m0", "m1", "m2");
    }
}
