// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Text;

namespace Starling.Engine.Tests;

/// <summary>A loopback server with fixed responses per path that records the last request for each path.</summary>
internal sealed class RecordingSite : IDisposable
{
    private readonly ConcurrentDictionary<string, byte[]> _responses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ReceivedRequest> _requests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.Ordinal);
    private StubHttpServer? _server;

    public string Origin => $"http://127.0.0.1:{_server!.Port}";

    public static async Task<RecordingSite> StartAsync()
    {
        var site = new RecordingSite();
        site._server = await StubHttpServer.StartAsync(site.Handle);
        return site;
    }

    public string Url(string path) => Origin + path;

    public void Html(string path, string html) => Respond(path, "200 OK", "text/html; charset=utf-8", "<!doctype html>" + html);

    public void Respond(string path, string status, string? contentType, string body, string extraHeaders = "") =>
        Respond(path, status, contentType, Encoding.UTF8.GetBytes(body), extraHeaders);

    public void Respond(string path, string status, string? contentType, byte[] body, string extraHeaders = "")
    {
        var type = contentType is null ? "" : $"Content-Type: {contentType}\r\n";
        _responses[path] = [.. Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\n{type}{extraHeaders}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n"), .. body];
    }

    public ReceivedRequest Request(string path) =>
        _requests.TryGetValue(path, out var request) ? request : throw new AssertFailedException($"No request for {path}.");

    public int RequestCount(string path) => _counts.GetValueOrDefault(path);

    public void Dispose() => _server?.Dispose();

    private byte[] Handle(string raw)
    {
        var request = ReceivedRequest.Parse(raw);
        _requests[request.Path] = request;
        _counts.AddOrUpdate(request.Path, 1, static (_, count) => count + 1);
        return _responses.TryGetValue(request.Path, out var response)
            ? response
            : Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    }
}

internal sealed record ReceivedRequest(string Method, string Path, IReadOnlyList<(string Name, string Value)> Headers, string Body)
{
    public static ReceivedRequest Parse(string raw)
    {
        var end = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var lines = raw[..end].Split("\r\n");
        var requestLine = lines[0].Split(' ');
        var headers = new List<(string, string)>();
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            headers.Add((line[..colon].Trim(), line[(colon + 1)..].Trim()));
        }

        return new ReceivedRequest(requestLine[0], requestLine[1].Split('?')[0], headers, raw[(end + 4)..]);
    }

    public string? Header(string name) =>
        Headers.Where(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).SingleOrDefault();
}
