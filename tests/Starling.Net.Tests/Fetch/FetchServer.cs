// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Starling.Net.Tests.Fetch;

/// <summary>A loopback HTTP server on its own port, so two servers are two
/// origins. It records every request it receives.</summary>
internal sealed class FetchServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    private FetchServer(HttpListener listener, string origin, Func<HttpListenerContext, Task> handler)
    {
        _listener = listener;
        Origin = origin;
        _loop = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                Requests.Enqueue(new Seen(ctx.Request.HttpMethod, ctx.Request.Url!.PathAndQuery, ctx.Request.Headers));
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await handler(ctx).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
                    {
                    }
                    finally
                    {
                        ctx.Response.Close();
                    }
                });
            }
        });
    }

    /// <summary>The serialized origin, such as <c>http://127.0.0.1:5000</c>.</summary>
    public string Origin { get; }

    public ConcurrentQueue<Seen> Requests { get; } = new();

    public static FetchServer Start(Action<HttpListenerContext> handler) =>
        Start(ctx =>
        {
            handler(ctx);
            return Task.CompletedTask;
        });

    public static FetchServer Start(Func<HttpListenerContext, Task> handler)
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var origin = $"http://127.0.0.1:{port}";
        var listener = new HttpListener();
        listener.Prefixes.Add(origin + "/");
        listener.Start();
        return new FetchServer(listener, origin, handler);
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _listener.Stop();
        _listener.Close();
        await _loop;
    }

    public sealed record Seen(string Method, string Path, System.Collections.Specialized.NameValueCollection Headers);
}
