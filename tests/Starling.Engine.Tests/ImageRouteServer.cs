// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Starling.Engine.Tests;

/// <summary>
/// A loopback server with one canned response per path. A path can be held
/// until the test releases it, so a test decides when a resource arrives. A
/// held request whose client goes away is reported through <see cref="Aborted"/>.
/// </summary>
internal sealed class ImageRouteServer : IDisposable
{
    private readonly ConcurrentDictionary<string, Func<byte[]>> _routes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _holds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _requested = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _aborted = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _served = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _requestHeads = new(StringComparer.Ordinal);
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();

    private ImageRouteServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public static Task<ImageRouteServer> StartAsync() => Task.FromResult(new ImageRouteServer());

    public string Origin => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public int Hits(string path) => _hits.TryGetValue(path, out var hits) ? hits : 0;

    /// <summary>The value of header <paramref name="name"/> in the last request
    /// for <paramref name="path"/>, or null.</summary>
    public string? RequestHeader(string path, string name)
    {
        if (!_requestHeads.TryGetValue(path, out var head))
        {
            return null;
        }

        foreach (var line in head.Split("\r\n"))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && line.AsSpan(0, colon).Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return line[(colon + 1)..].Trim();
            }
        }

        return null;
    }

    public void Page(string path, string html) =>
        _routes[path] = () => Response(200, "text/html", Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + html + "</body></html>"));

    /// <summary>An SVG image of one color, <paramref name="width"/> by <paramref name="height"/>.</summary>
    public void Svg(string path, int width, int height, string color, string? extraHeaders = null) =>
        _routes[path] = () => Response(200, "image/svg+xml", Encoding.UTF8.GetBytes(SvgText(width, height, color)), extraHeaders);

    public void Raw(string path, Func<byte[]> response) => _routes[path] = response;

    /// <summary>Holds responses for <paramref name="path"/> until <see cref="Release"/>.</summary>
    public void Hold(string path) => _holds[path] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release(string path) => _holds[path].TrySetResult();

    /// <summary>Completes when a request for <paramref name="path"/> arrives.</summary>
    public Task Requested(string path) => Signal(_requested, path).Task;

    /// <summary>Completes when the client of a held request for <paramref name="path"/> closes its connection.</summary>
    public Task Aborted(string path) => Signal(_aborted, path).Task;

    /// <summary>Completes once the whole response for <paramref name="path"/> is written and the connection closed.</summary>
    public Task Served(string path) => Signal(_served, path).Task;

    public static string SvgText(int width, int height, string color) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}"><rect width="{width}" height="{height}" fill="{color}"/></svg>""";

    public static byte[] Response(int status, string contentType, byte[] body, string? extraHeaders = null)
    {
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} X\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n{extraHeaders}Connection: close\r\n\r\n");
        return [.. head, .. body];
    }

    private static TaskCompletionSource Signal(ConcurrentDictionary<string, TaskCompletionSource> signals, string path) =>
        signals.GetOrAdd(path, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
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
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[16384];
                var length = 0;
                while (!Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(length), _cts.Token);
                    if (read == 0)
                    {
                        return;
                    }

                    length += read;
                }

                var request = Encoding.ASCII.GetString(buffer, 0, length);
                var parts = request[..request.IndexOf('\r', StringComparison.Ordinal)].Split(' ');
                var path = parts.Length > 1 ? parts[1] : "/";
                _requestHeads[path] = request;
                _hits.AddOrUpdate(path, 1, static (_, n) => n + 1);
                Signal(_requested, path).TrySetResult();
                if (_holds.TryGetValue(path, out var hold) && !hold.Task.IsCompleted)
                {
                    // A read that ends while the response is held means the client left.
                    var closed = stream.ReadAsync(new byte[1], _cts.Token).AsTask();
                    if (await Task.WhenAny(hold.Task, closed) == closed)
                    {
                        Signal(_aborted, path).TrySetResult();
                        return;
                    }
                }

                var response = _routes.TryGetValue(path, out var route)
                    ? route()
                    : Response(404, "text/plain", "missing"u8.ToArray());
                await stream.WriteAsync(response, _cts.Token);
                await stream.FlushAsync(_cts.Token);
                client.Close();
                Signal(_served, path).TrySetResult();
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // The client or the server went away.
            }
        }
    }

    public void Dispose()
    {
        foreach (var hold in _holds.Values)
        {
            hold.TrySetResult();
        }

        _cts.Cancel();
        _listener.Stop();
        _cts.Dispose();
    }
}
