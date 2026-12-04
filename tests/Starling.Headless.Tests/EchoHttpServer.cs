// SPDX-License-Identifier: Apache-2.0
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Starling.Headless.Tests;

/// <summary>
/// A loopback HTTP server that answers every request with a page of three
/// paragraphs: the method and path, the Content-Type (or "-"), and the body.
/// </summary>
internal sealed class EchoHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();

    private EchoHttpServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Url(string path) => $"http://localhost:{Port}{path}";

    public static EchoHttpServer Start() => new();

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
            var stream = client.GetStream();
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
            var body = Encoding.UTF8.GetString([.. received], headerEnd, contentLength);
            var page = Encoding.UTF8.GetBytes(
                "<!doctype html><title>Echo</title>"
                + $"<p>{WebUtility.HtmlEncode(requestLine[0] + " " + requestLine[1])}</p>"
                + $"<p>{WebUtility.HtmlEncode(Header(head, "Content-Type") ?? "-")}</p>"
                + $"<p>{WebUtility.HtmlEncode(body)}</p>");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(page);
        }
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
