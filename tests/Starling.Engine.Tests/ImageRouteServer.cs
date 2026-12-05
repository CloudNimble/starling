// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Text;

namespace Starling.Engine.Tests;

/// <summary>
/// A loopback server with one canned response per path. A path can be held
/// until the test releases it, so a test decides when a resource arrives.
/// </summary>
internal sealed class ImageRouteServer : IDisposable
{
    private readonly ConcurrentDictionary<string, Func<byte[]>> _routes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _holds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);
    private readonly StubHttpServer _server;

    private ImageRouteServer(StubHttpServer server) => _server = server;

    public static async Task<ImageRouteServer> StartAsync()
    {
        ImageRouteServer? self = null;
        var server = await StubHttpServer.StartAsync(request => self!.Handle(request));
        self = new ImageRouteServer(server);
        return self;
    }

    public string Origin => $"http://127.0.0.1:{_server.Port}";

    public int Hits(string path) => _hits.TryGetValue(path, out var hits) ? hits : 0;

    public void Page(string path, string html) =>
        _routes[path] = () => Response(200, "text/html", Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + html + "</body></html>"));

    /// <summary>An SVG image of one color, <paramref name="width"/> by <paramref name="height"/>.</summary>
    public void Svg(string path, int width, int height, string color, string? extraHeaders = null) =>
        _routes[path] = () => Response(200, "image/svg+xml", Encoding.UTF8.GetBytes(SvgText(width, height, color)), extraHeaders);

    public void Raw(string path, Func<byte[]> response) => _routes[path] = response;

    /// <summary>Holds responses for <paramref name="path"/> until <see cref="Release"/>.</summary>
    public void Hold(string path) => _holds[path] = new SemaphoreSlim(0);

    public void Release(string path) => _holds[path].Release(1000);

    public static string SvgText(int width, int height, string color) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}"><rect width="{width}" height="{height}" fill="{color}"/></svg>""";

    public static byte[] Response(int status, string contentType, byte[] body, string? extraHeaders = null)
    {
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} X\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n{extraHeaders}Connection: close\r\n\r\n");
        return [.. head, .. body];
    }

    private byte[] Handle(string request)
    {
        var line = request.AsSpan(0, Math.Max(0, request.IndexOf('\r', StringComparison.Ordinal)));
        var parts = line.ToString().Split(' ');
        var path = parts.Length > 1 ? parts[1] : "/";
        _hits.AddOrUpdate(path, 1, static (_, n) => n + 1);
        if (_holds.TryGetValue(path, out var hold))
        {
            hold.Wait(TimeSpan.FromSeconds(30));
        }

        return _routes.TryGetValue(path, out var route)
            ? route()
            : Response(404, "text/plain", "missing"u8.ToArray());
    }

    public void Dispose()
    {
        foreach (var hold in _holds.Values)
        {
            hold.Release(1000);
        }

        _server.Dispose();
    }
}
