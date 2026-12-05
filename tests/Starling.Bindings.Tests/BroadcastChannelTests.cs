// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Bindings.Backend;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Net;
using Starling.Spec;
using Starling.Url;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class BroadcastChannelTests
{
    private const string Logger = """
        globalThis.log = function (value) {
            var root = document.documentElement, previous = root.getAttribute('data-log');
            root.setAttribute('data-log', previous === null ? String(value) : previous + ';' + value);
        };
        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 Broadcasting to other browsing contexts")]
    public void Messages_reach_other_same_origin_channels_with_the_same_name_but_not_the_sender()
    {
        var hub = new BroadcastChannelHub();
        using var a = new Window("https://a.test/one.html", hub);
        using var b = new Window("https://a.test/two.html", hub);
        using var other = new Window("https://b.test/", hub);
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

        Pump(a, b, other);

        a.Log.Should().Equal("sent", "sibling:1", "sibling:2");
        b.Log.Should().Equal("b:1:1,2:https://a.test:MessageEvent:true:null:0", "b:2:1,2:https://a.test:MessageEvent:true:null:0");
        other.Log.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    public void Each_receiver_gets_its_own_copy_of_the_data()
    {
        var hub = new BroadcastChannelHub();
        using var a = new Window("https://a.test/", hub);
        using var b = new Window("https://a.test/", hub);
        using var c = new Window("https://a.test/", hub);
        b.Run("new BroadcastChannel('c').onmessage = function (e) { e.data[0] = 99; log(e.data[0]); };");
        c.Run("new BroadcastChannel('c').onmessage = function (e) { log(e.data[0] + ':' + (e.data instanceof Uint8Array)); };");
        a.Run("var bytes = new Uint8Array([7]); new BroadcastChannel('c').postMessage(bytes); bytes[0] = 1;");

        Pump(a, b, c);

        b.Log.Should().Equal("99");
        c.Log.Should().Equal("7:true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-postmessage", "9.5 postMessage()")]
    public void A_frame_window_receives_on_its_parents_loop()
    {
        var hub = new BroadcastChannelHub();
        using var a = new Window("https://a.test/", hub);
        a.Run("""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var child = frame.contentWindow;
            var sender = new child.BroadcastChannel('c');
            new child.BroadcastChannel('c').onmessage = function (e) {
                log('frame got ' + e.data.n + ':' + (e.data instanceof child.Object) + ':' + e.origin);
            };
            new BroadcastChannel('c').onmessage = function () { log('top got it'); };
            sender.postMessage({ n: 1 });
            log('sent');
            """);

        Pump(a);

        // The about:blank frame has an opaque origin, so only its own channels match.
        a.Log.Should().Equal("sent", "frame got 1:true:null");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#dom-broadcastchannel-close", "9.5 close()")]
    public void A_closed_channel_rejects_posts_and_receives_nothing()
    {
        var hub = new BroadcastChannelHub();
        using var a = new Window("https://a.test/", hub);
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

        Pump(a);

        a.Log.Should().Equal("InvalidStateError:true", "DataCloneError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/web-messaging.html#broadcastchannel", "9.5 BroadcastChannel interface")]
    public void Interface_follows_web_idl()
    {
        var hub = new BroadcastChannelHub();
        using var a = new Window("https://a.test/", hub);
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
        using var a = new Window("https://a.test/", hub);
        var b = new Window("https://a.test/", hub);
        b.Run("new BroadcastChannel('c').onmessage = function () { log('late'); };");
        a.Run("var bc = new BroadcastChannel('c');");
        hub.Count.Should().Be(2);

        b.Dispose();
        a.Run("bc.postMessage(1);");
        Pump(a, b);

        hub.Count.Should().Be(1);
        b.Log.Should().BeEmpty();
    }

    private static void Pump(params Window[] windows)
    {
        for (var i = 0; i < 100; i++)
        {
            var busy = false;
            foreach (var window in windows)
            {
                busy |= !window.Disposed && window.Session.PumpOnce();
            }

            if (!busy)
            {
                return;
            }
        }
    }

    private sealed class Window : IDisposable
    {
        private readonly Element _html;
        private readonly StarlingHttpClient _http = new();

        public Window(string url, BroadcastChannelHub hub)
        {
            var document = new Document();
            _html = document.CreateElement("html");
            document.AppendChild(_html);
            _html.AppendChild(document.CreateElement("body"));
            var history = new SessionHistory();
            history.Navigate(url);
            Session = new StarlingScriptEngineFactory().CreateSession(new ScriptSessionOptions(
                Document: document,
                BaseUrl: UrlParser.Parse(url).Value,
                Fetcher: static (_, _) => Task.FromResult<string?>(null),
                Http: _http,
                LayoutHost: null,
                LoggerFactory: NullLoggerFactory.Instance)
            {
                WindowState = new WindowState(new WebStorage(), new WebStorage(), hub, history, new Js.Hosting.IndexedDb.IndexedDbStorage(new Js.Hosting.IndexedDb.InMemoryIndexedDbStore()),
                    NavigationTiming.StartNow(NavigationTimingType.Navigate)),
                DevicePixelRatio = 1,
            });
            Session.RunClassicScript(Logger, "setup.js");
        }

        public IScriptSession Session { get; }

        public bool Disposed { get; private set; }

        public string[] Log => _html.GetAttribute("data-log")?.Split(';') ?? [];

        public void Run(string source) => Session.RunClassicScript(source, "test.js");

        public void Dispose()
        {
            if (Disposed)
            {
                return;
            }

            Disposed = true;
            Session.Dispose();
            _http.Dispose();
        }
    }
}
