// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Starling.Engine.Tests;

/// <summary>
/// A loopback HTTP server with fixed routes. A page route answers with its HTML, a script route with its JavaScript,
/// a redirect route answers 302,
/// and <c>/echo</c> answers with a page whose paragraphs hold the method and path, the Content-Type (or "-") and the
/// body. A held route answers only once the test releases it. The server counts the requests for each path, query
/// excluded.
/// </summary>
internal sealed class RoutedHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, string> _pages = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _scripts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _redirects = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _holds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _firstHits = new(StringComparer.Ordinal);

    private RoutedHttpServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Url(string path) => $"http://127.0.0.1:{Port}{path}";

    public static RoutedHttpServer Start() => new();

    /// <summary>Serve <paramref name="html"/> inside a doctype at <paramref name="path"/> and return its URL.</summary>
    public string Page(string path, string html)
    {
        _pages[path] = "<!doctype html><html><body>" + html + "</body></html>";
        return Url(path);
    }

    /// <summary>Serve <paramref name="source"/> as <c>text/javascript</c> at <paramref name="path"/>.</summary>
    public void Script(string path, string source) => _scripts[path] = source;

    public void Redirect(string path, string location) => _redirects[path] = location;

    /// <summary>Hold the answers for <paramref name="path"/> until the returned source completes.</summary>
    public TaskCompletionSource Hold(string path)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _holds[path] = release;
        return release;
    }

    public int Hits(string path) => _hits.TryGetValue(path, out var hits) ? hits : 0;

    /// <summary>Completes when the server first receives a request for <paramref name="path"/>.</summary>
    public Task FirstHit(string path) => _firstHits.GetOrAdd(path, _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = ServeAsync(client);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await ServeOneAsync(client.GetStream());
            }
            catch (IOException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task ServeOneAsync(NetworkStream stream)
    {
        var received = new List<byte>();
        var buffer = new byte[8192];
        var headerEnd = -1;
        var contentLength = 0;
        while (headerEnd < 0 || received.Count < headerEnd + contentLength)
        {
            var n = await stream.ReadAsync(buffer, _stop.Token);
            if (n == 0)
            {
                return;
            }

            received.AddRange(buffer.AsSpan(0, n));
            if (headerEnd < 0 && IndexOfBlankLine(received) is var end and >= 0)
            {
                headerEnd = end;
                contentLength = int.TryParse(Header(Encoding.ASCII.GetString([.. received], 0, headerEnd), "Content-Length"), out var length) ? length : 0;
            }
        }

        var head = Encoding.ASCII.GetString([.. received], 0, headerEnd);
        var requestLine = head[..head.IndexOf("\r\n", StringComparison.Ordinal)].Split(' ');
        var target = requestLine[1];
        var path = target.Split('?')[0];
        _hits.AddOrUpdate(path, 1, (_, count) => count + 1);
        _firstHits.GetOrAdd(path, _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        if (_holds.TryGetValue(path, out var hold))
        {
            await hold.Task.WaitAsync(_stop.Token);
        }

        string status;
        string extra = "";
        string html;
        var contentType = "text/html; charset=utf-8";
        if (_redirects.TryGetValue(path, out var location))
        {
            status = "302 Found";
            extra = $"Location: {location}\r\n";
            html = "";
        }
        else if (path == "/echo")
        {
            var body = Encoding.UTF8.GetString([.. received], headerEnd, contentLength);
            status = "200 OK";
            html = "<!doctype html><title>Echo</title>"
                + $"<p id=line>{WebUtility.HtmlEncode(requestLine[0] + " " + target)}</p>"
                + $"<p id=type>{WebUtility.HtmlEncode(Header(head, "Content-Type") ?? "-")}</p>"
                + $"<pre id=body>{WebUtility.HtmlEncode(body)}</pre>";
        }
        else if (_scripts.TryGetValue(path, out var script))
        {
            status = "200 OK";
            html = script;
            contentType = "text/javascript; charset=utf-8";
        }
        else if (_pages.TryGetValue(path, out var page))
        {
            status = "200 OK";
            html = page;
        }
        else
        {
            status = "404 Not Found";
            html = "<!doctype html><title>Missing</title>";
        }

        var bytes = Encoding.UTF8.GetBytes(html);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\n{extra}Content-Type: {contentType}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"), _stop.Token);
        await stream.WriteAsync(bytes, _stop.Token);
    }

    private static int IndexOfBlankLine(List<byte> data)
    {
        for (var i = 0; i + 3 < data.Count; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            {
                return i + 4;
            }
        }

        return -1;
    }

    private static string? Header(string head, string name)
    {
        foreach (var line in head.Split("\r\n"))
        {
            if (line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
            {
                return line[(name.Length + 1)..].Trim();
            }
        }

        return null;
    }
}
