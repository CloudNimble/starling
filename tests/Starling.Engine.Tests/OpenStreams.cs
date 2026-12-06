// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Starling.Engine.Tests;

/// <summary>A loopback server on its own origin that opens a WebSocket at <c>/socket</c> and an event stream
/// at <c>/events</c>, sends one message on each and keeps them open until the client closes them.</summary>
internal sealed class OpenStreams : IDisposable
{
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _opened = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _closed = new(StringComparer.Ordinal);

    public OpenStreams()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    private string Authority => $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public string Url(string path) => $"http://{Authority}{path}";

    public string WebSocketUrl(string path) => $"ws://{Authority}{path}";

    /// <summary>Completes once the stream at <paramref name="path"/> has sent its first message.</summary>
    public Task Opened(string path) => Signal(_opened, path).Task;

    /// <summary>Completes once the client has closed the stream at <paramref name="path"/>.</summary>
    public Task Closed(string path) => Signal(_closed, path).Task;

    private static TaskCompletionSource Signal(ConcurrentDictionary<string, TaskCompletionSource> signals, string path)
        => signals.GetOrAdd(path, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The server is shutting down.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            string? path = null;
            try
            {
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream);
                path = head.Split(' ')[1];
                var response = path == "/socket" ? Handshake(head) : EventStream();
                await stream.WriteAsync(response, _stop.Token);
                Signal(_opened, path).TrySetResult();

                // A WebSocket close frame or the end of the connection closes the stream.
                var buffer = new byte[256];
                while (await stream.ReadAsync(buffer, _stop.Token) is var read and > 0)
                {
                    if (path == "/socket" && (buffer[0] & 0x0F) == 0x8)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // The client or the server went away.
            }

            if (path is not null && !_stop.IsCancellationRequested)
            {
                Signal(_closed, path).TrySetResult();
            }
        }
    }

    private async Task<string> ReadHeadAsync(NetworkStream stream)
    {
        var buffer = new byte[8192];
        var length = 0;
        while (!Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), _stop.Token);
            if (read == 0)
            {
                throw new IOException("The client closed before its request head.");
            }

            length += read;
        }

        return Encoding.ASCII.GetString(buffer, 0, length);
    }

    private static byte[] Handshake(string head)
    {
        var key = head.Split("\r\n").First(static line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
            .Split(':', 2)[1].Trim();
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        var response = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n");
        return [.. response, 0x81, 0x02, (byte)'h', (byte)'i'];
    }

    private static byte[] EventStream() => Encoding.ASCII.GetBytes(
        "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-cache\r\n\r\ndata: hi\n\n");

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
