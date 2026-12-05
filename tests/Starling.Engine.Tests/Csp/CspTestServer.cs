// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Starling.Engine.Tests.Csp;

/// <summary>A loopback server on its own port, so two servers are two origins.
/// It serves fixed routes and counts every request by path.</summary>
internal sealed class CspTestServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly ConcurrentDictionary<string, Route> _routes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);

    private CspTestServer(HttpListener listener, string origin)
    {
        _listener = listener;
        Origin = origin;
        _loop = Task.Run(LoopAsync);
    }

    /// <summary>The serialized origin, such as <c>http://127.0.0.1:5000</c>.</summary>
    public string Origin { get; }

    public sealed record Route(string ContentType, string Body)
    {
        public IReadOnlyList<(string Name, string Value)> Headers { get; init; } = [];

        public int Status { get; init; } = 200;
    }

    public static CspTestServer Start()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var origin = $"http://127.0.0.1:{port}";
        var listener = new HttpListener();
        listener.Prefixes.Add(origin + "/");
        listener.Start();
        return new CspTestServer(listener, origin);
    }

    public void Serve(string path, Route route) => _routes[path] = route;

    /// <summary>Serves an HTML page with the given response headers.</summary>
    public void Page(string path, string html, params (string Name, string Value)[] headers) =>
        Serve(path, new Route("text/html; charset=utf-8", html) { Headers = headers });

    /// <summary>Answers <paramref name="path"/> with a 302 to <paramref name="location"/>.</summary>
    public void Redirect(string path, string location, params (string Name, string Value)[] headers) =>
        Serve(path, new Route("text/html", "") { Status = 302, Headers = [("Location", location), .. headers] });

    public int Hits(string path) => _hits.GetValueOrDefault(path);

    public int TotalHits => _hits.Values.Sum();

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            var path = ctx.Request.Url!.AbsolutePath;
            _hits.AddOrUpdate(path, 1, static (_, n) => n + 1);
            try
            {
                ctx.Response.AddHeader("Access-Control-Allow-Origin", "*");
                if (_routes.TryGetValue(path, out var route))
                {
                    ctx.Response.StatusCode = route.Status;
                    ctx.Response.ContentType = route.ContentType;
                    foreach (var (name, value) in route.Headers)
                    {
                        ctx.Response.AddHeader(name, value);
                    }

                    var bytes = Encoding.UTF8.GetBytes(route.Body);
                    await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                }
                else
                {
                    ctx.Response.StatusCode = 404;
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
            {
            }
            finally
            {
                ctx.Response.Close();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        _listener.Close();
        await _loop.ConfigureAwait(false);
        _cts.Dispose();
    }
}
