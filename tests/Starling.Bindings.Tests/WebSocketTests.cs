// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// <c>WebSocket</c> and <c>CloseEvent</c> against a loopback server in the
/// test process.
/// </summary>
[TestClass]
public sealed class WebSocketTests
{
    private const string Spec = "websockets";
    private const string InterfaceUrl = "https://websockets.spec.whatwg.org/#the-websocket-interface";
    private const string InterfaceSection = "3.1 The WebSocket interface";
    private const string CloseUrl = "https://websockets.spec.whatwg.org/#dom-websocket-close";
    private const string CloseSection = "3.1 close()";
    private const string SendUrl = "https://websockets.spec.whatwg.org/#dom-websocket-send";
    private const string SendSection = "3.2 send()";
    private const string FeedbackUrl = "https://websockets.spec.whatwg.org/#feedback-from-the-protocol";
    private const string FeedbackSection = "4 Feedback from the protocol";
    private const string CloseEventUrl = "https://websockets.spec.whatwg.org/#the-closeevent-interface";
    private const string CloseEventSection = "5 The CloseEvent interface";

    [SpecFact]
    [Spec(Spec, InterfaceUrl, InterfaceSection)]
    public void Interface_has_constants_and_requires_new()
    {
        using var page = new SessionPage();
        page.Run("""
            var thrown = 'none';
            try { WebSocket('ws://127.0.0.1:1/'); } catch (e) { thrown = e.constructor.name; }
            log([WebSocket.length, WebSocket.CONNECTING, WebSocket.OPEN, WebSocket.CLOSING, WebSocket.CLOSED,
                 WebSocket.prototype.CLOSED, Object.getPrototypeOf(WebSocket.prototype) === EventTarget.prototype,
                 Object.prototype.toString.call(WebSocket.prototype), thrown, typeof Object.getOwnPropertyDescriptor(WebSocket.prototype, 'onmessage').get].join('|'));
            """);

        page.Log.Should().Equal("1|0|1|2|3|3|true|[object WebSocket]|TypeError|function");
    }

    [SpecFact]
    [Spec(Spec, InterfaceUrl, InterfaceSection)]
    public void Constructor_rejects_bad_urls_and_protocols_with_syntax_error()
    {
        using var page = new SessionPage();
        page.Run("""
            function attempt(url, protocols) {
                try { new WebSocket(url, protocols); return 'created'; } catch (e) { return e.name; }
            }
            log([attempt('ftp://127.0.0.1/'), attempt('ws://127.0.0.1/#x'), attempt('ws://127.0.0.1/#'),
                 attempt('http://[::1'), attempt('ws://127.0.0.1:1/', ''), attempt('ws://127.0.0.1:1/', ['a', 'a']),
                 attempt('ws://127.0.0.1:1/', ['echo', 'eCho']), attempt('ws://127.0.0.1:1/', ['a b']),
                 attempt('ws://127.0.0.1:1/', 'chat')].join('|'));
            """);

        page.Log.Should().Equal("SyntaxError|SyntaxError|SyntaxError|SyntaxError|SyntaxError|SyntaxError|SyntaxError|SyntaxError|created");
    }

    [SpecFact]
    [Spec(Spec, InterfaceUrl, InterfaceSection)]
    public async Task New_socket_reports_its_initial_state_and_resolved_url()
    {
        await using var server = await LocalServer.Start(_ => { });
        using var page = new LoopbackPage(server.BaseUrl + "/app/page.html");
        page.Run("""
            var ws = new WebSocket('socket?x=1');
            var https = new WebSocket('http://127.0.0.1:1/a');
            log([ws.url === location.origin.replace('http:', 'ws:') + '/app/socket?x=1', https.url, ws.readyState,
                 ws.bufferedAmount, ws.protocol === '', ws.extensions === '', ws.binaryType].join('|'));
            ws.binaryType = 'arraybuffer';
            ws.binaryType = 'text';
            log(ws.binaryType);
            ws.close(); https.close();
            """);

        page.Log.Should().Equal("true|ws://127.0.0.1:1/a|0|0|true|true|blob", "arraybuffer");
    }

    [SpecFact]
    [Spec(Spec, SendUrl, SendSection)]
    public void Send_while_connecting_throws_invalid_state_error()
    {
        using var page = new SessionPage();
        page.Run("""
            var ws = new WebSocket('ws://127.0.0.1:1/');
            try { ws.send('x'); log('sent'); } catch (e) { log(e.name); }
            ws.close();
            """);

        page.Log.Should().Equal("InvalidStateError");
    }

    [SpecFact]
    [Spec(Spec, CloseUrl, CloseSection)]
    public void Close_validates_code_before_reason()
    {
        using var page = new SessionPage();
        page.Run("""
            function attempt(code, reason) {
                var ws = new WebSocket('ws://127.0.0.1:1/');
                try { ws.close(code, reason); return 'ok' + ws.readyState; } catch (e) { return e.name; } finally { ws.close(); }
            }
            var long = new Array(125).join('a');
            var twoByte = new Array(62).join('é') + 'a';
            log([attempt(1001), attempt(2999), attempt(5000), attempt(0), attempt(65536 + 1000), attempt(1001, long),
                 attempt(1000, long), attempt(1000, twoByte), attempt(999.6), attempt(4999.4), attempt(undefined, 'r'),
                 attempt(1000, '\ud800')].join('|'));
            """);

        page.Log.Should().Equal("InvalidAccessError|InvalidAccessError|InvalidAccessError|InvalidAccessError|InvalidAccessError|InvalidAccessError|SyntaxError|ok2|ok2|ok2|ok2|ok2");
    }

    [SpecFact]
    [Spec(Spec, CloseEventUrl, CloseEventSection)]
    public void CloseEvent_constructor_reads_its_init_dictionary()
    {
        using var page = new SessionPage();
        page.Run("""
            var plain = new CloseEvent('close');
            var init = new CloseEvent('x', { wasClean: true, code: 70000, reason: 'bye', bubbles: true });
            var thrown = 'none';
            try { new CloseEvent(); } catch (e) { thrown = e.constructor.name; }
            log([CloseEvent.length, plain instanceof Event, plain.wasClean, plain.code, plain.reason === '',
                 init.wasClean, init.code, init.reason, init.bubbles, init.type, thrown,
                 Object.prototype.toString.call(plain)].join('|'));
            """);

        page.Log.Should().Equal("1|true|false|0|true|true|4464|bye|true|x|TypeError|[object CloseEvent]");
    }

    [SpecFact]
    [Spec(Spec, FeedbackUrl, FeedbackSection)]
    public async Task Echo_round_trip_fires_open_messages_and_clean_close_in_order()
    {
        await using var server = await LocalServer.Start(EchoAsync);
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/echo', ['chat', 'other']);
            var count = 0;
            ws.onopen = function (e) {
                log(['open', ws.readyState, ws.protocol, e.target === ws, e.isTrusted].join(','));
                ws.send('héllo');
                log('buffered,' + ws.bufferedAmount);
                ws.send(new Uint8Array([1, 2, 3, 4]).subarray(1, 3));
                ws.send(new Blob(['blob!']));
                ws.send(new Uint8Array([9, 8]).buffer);
            };
            ws.addEventListener('message', function (e) {
                count++;
                var d = e.data;
                var shown = typeof d === 'string' ? d
                    : d instanceof Blob ? 'blob' + d.size
                    : 'buffer' + new Uint8Array(d).join('-');
                log(['message', e instanceof MessageEvent, e.origin === ws.url.replace('/echo', ''), e.target === ws, shown].join(','));
                if (count === 2) { ws.binaryType = 'arraybuffer'; }
                if (count === 4) { ws.close(1000, 'bye'); log('closing,' + ws.readyState); }
            });
            ws.onclose = function (e) {
                log(['close', e instanceof CloseEvent, e.wasClean, e.code, e.reason, ws.readyState, ws.bufferedAmount].join(','));
            };
            ws.onerror = function () { log('error'); };
            """);

        await page.PumpUntil(() => page.Log.Any(l => l.StartsWith("close,", StringComparison.Ordinal)));

        page.Log.Should().Equal(
            "open,1,chat,true,true",
            "buffered,6",
            "message,true,true,true,héllo",
            "message,true,true,true,blob2",
            "message,true,true,true,buffer98-108-111-98-33",
            "message,true,true,true,buffer9-8",
            "closing,2",
            "close,true,true,1000,bye,3,0");
    }

    [SpecFact]
    [Spec(Spec, FeedbackUrl, FeedbackSection)]
    public async Task Server_close_reports_its_code_and_reason()
    {
        await using var server = await LocalServer.Start(async ctx =>
        {
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            await ws.CloseAsync((WebSocketCloseStatus)4001, "server says", CancellationToken.None);
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/coded');
            ws.onerror = function () { log('error'); };
            ws.onclose = function (e) { log([e.wasClean, e.code, e.reason].join(',')); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true,4001,server says");
    }

    [PendingFact("ClientWebSocket reports an empty close frame as NormalClosure, so the socket cannot tell 1005 from 1000.")]
    [Spec(Spec, FeedbackUrl, FeedbackSection)]
    public Task Close_frame_without_status_reports_1005() => RawFrameAsync([0x88, 0x00], "true,1005");

    [SpecFact]
    [Spec(Spec, FeedbackUrl, FeedbackSection)]
    [DataRow(new byte[] { 0x88, 0x02, 0x03, 0xED }, "error;false,1006")]
    [DataRow(new byte[] { 0x81, 0x01, 0xFF }, "error;false,1006")]
    public Task Protocol_error_fails_the_connection(byte[] frame, string expected) => RawFrameAsync(frame, expected);

    private static async Task RawFrameAsync(byte[] frame, string expected)
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serve = RawServeAsync(listener, frame);
        using var page = new LoopbackPage($"http://127.0.0.1:{port}/");
        page.Run("""
            var ws = new WebSocket('ws://' + location.host + '/raw');
            ws.onerror = function () { log('error'); };
            ws.onclose = function (e) { log([e.wasClean, e.code].join(',')); };
            """);

        await page.PumpUntil(() => page.Log.Any(l => l.Contains(',', StringComparison.Ordinal)));
        await serve.WaitAsync(TimeSpan.FromSeconds(10));

        string.Join(";", page.Log).Should().Be(expected);
    }

    // A server that completes the opening handshake by hand and then writes
    // one frame, so tests can send frames a conforming server would not.
    private static async Task RawServeAsync(System.Net.Sockets.TcpListener listener, byte[] frame)
    {
        using var client = await listener.AcceptTcpClientAsync();
        var stream = client.GetStream();
        var request = new StringBuilder();
        var buffer = new byte[1];
        while (!request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(buffer) == 0)
            {
                return;
            }

            request.Append((char)buffer[0]);
        }

        var key = request.ToString().Split("\r\n").First(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))[18..].Trim();
        var accept = Convert.ToBase64String(System.Security.Cryptography.SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
        await stream.WriteAsync(frame);
        var drain = new byte[256];
        try
        {
            while (await stream.ReadAsync(drain).AsTask().WaitAsync(TimeSpan.FromSeconds(5)) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
        }
    }

    [SpecFact]
    [Spec(Spec, FeedbackUrl, FeedbackSection)]
    public async Task Refused_connection_fires_error_then_unclean_close()
    {
        await using var server = await LocalServer.Start(ctx => { ctx.Response.StatusCode = 404; });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/nothing');
            ws.onopen = function () { log('open'); };
            ws.onerror = function (e) { log(['error', ws.readyState, e.constructor.name].join(',')); };
            ws.onclose = function (e) { log(['close', e.wasClean, e.code, ws.readyState].join(',')); };
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("error,3,Event", "close,false,1006,3");
    }

    [SpecFact]
    [Spec(Spec, CloseUrl, CloseSection)]
    public async Task Close_while_connecting_fails_the_connection_without_open()
    {
        var accept = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await accept.Task;
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            await ws.ReceiveAsync(new byte[16], CancellationToken.None);
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/slow');
            ws.onopen = function () { log('open'); };
            ws.onerror = function () { log('error'); };
            ws.onclose = function (e) { log(['close', e.wasClean, e.code].join(',')); };
            ws.close();
            log('state,' + ws.readyState);
            ws.send('dropped');
            log('buffered,' + ws.bufferedAmount);
            """);
        accept.SetResult();

        await page.PumpUntilLogged(4);
        await page.PumpFor(100);

        page.Log.Should().Equal("state,2", "buffered,7", "error", "close,false,1006");
    }

    [SpecFact]
    [Spec(Spec, InterfaceUrl, InterfaceSection)]
    public async Task Handshake_sends_the_document_origin_and_its_cookies()
    {
        var seen = new ConcurrentDictionary<string, string?>();
        await using var server = await LocalServer.Start(async ctx =>
        {
            seen["Origin"] = ctx.Request.Headers["Origin"];
            seen["Cookie"] = ctx.Request.Headers["Cookie"];
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            document.cookie = 'session=s1; path=/';
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/');
            ws.onclose = function () { log('closed'); };
            """);

        await page.PumpUntilLogged(1);

        seen["Origin"].Should().Be(server.BaseUrl);
        seen["Cookie"].Should().Be("session=s1");
    }

    [TestMethod]
    public async Task Open_socket_does_not_keep_the_session_busy_but_the_handshake_does()
    {
        var accept = new TaskCompletionSource();
        await using var server = await LocalServer.Start(async ctx =>
        {
            await accept.Task;
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            await ws.ReceiveAsync(new byte[16], CancellationToken.None);
        });
        using var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/');
            ws.onopen = function () { log('open'); };
            """);
        var busyDuringHandshake = page.Session.HasPendingHostAsyncWork;
        accept.SetResult();

        await page.PumpUntilLogged(1);
        var busyWhileOpen = page.Session.HasPendingHostAsyncWork;
        var pumpedWhileOpen = page.Session.PumpOnce();

        busyDuringHandshake.Should().BeTrue();
        busyWhileOpen.Should().BeFalse();
        pumpedWhileOpen.Should().BeFalse();
    }

    [TestMethod]
    public async Task Disposing_the_session_closes_its_sockets()
    {
        var serverSaw = new TaskCompletionSource<string>();
        await using var server = await LocalServer.Start(async ctx =>
        {
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            try
            {
                var result = await ws.ReceiveAsync(new byte[16], CancellationToken.None);
                serverSaw.TrySetResult(result.MessageType.ToString());
            }
            catch (WebSocketException)
            {
                serverSaw.TrySetResult("aborted");
            }
        });
        var page = new LoopbackPage(server.BaseUrl + "/");
        page.Run("""
            var ws = new WebSocket(location.origin.replace('http:', 'ws:') + '/');
            ws.onopen = function () { log('open'); };
            ws.onclose = function () { log('close'); };
            """);
        await page.PumpUntilLogged(1);

        page.Session.Dispose();
        var outcome = await serverSaw.Task.WaitAsync(TimeSpan.FromSeconds(10));
        page.Http.Dispose();

        outcome.Should().BeOneOf("aborted", "Close");
        page.Log.Should().Equal("open");
    }

    private static async Task EchoAsync(HttpListenerContext ctx)
    {
        var requested = ctx.Request.Headers["Sec-WebSocket-Protocol"]?.Split(',')[0].Trim();
        var ws = (await ctx.AcceptWebSocketAsync(requested)).WebSocket;
        var buffer = new byte[4096];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, CancellationToken.None);
                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                await ws.CloseOutputAsync(ws.CloseStatus ?? WebSocketCloseStatus.Empty, ws.CloseStatusDescription, CancellationToken.None);
                return;
            }

            await ws.SendAsync(message.ToArray(), result.MessageType, true, CancellationToken.None);
        }
    }
}
