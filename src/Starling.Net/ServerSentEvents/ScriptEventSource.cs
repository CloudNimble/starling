// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.ServerSentEvents;

/// <summary>The <c>readyState</c> values of <c>EventSource</c>.</summary>
public enum EventSourceReadyState : ushort
{
    Connecting = 0,
    Open = 1,
    Closed = 2,
}

/// <summary>An event that <c>EventSource</c> fires.</summary>
public abstract record EventSourceEvent
{
    private EventSourceEvent()
    {
    }

    public sealed record Opened : EventSourceEvent;

    public sealed record Errored : EventSourceEvent;

    /// <summary>A <c>MessageEvent</c> named <paramref name="Type"/>.
    /// <paramref name="Origin"/> is the origin of the stream's final URL.</summary>
    public sealed record Message(string Type, string Data, string LastEventId, string Origin) : EventSourceEvent;
}

/// <summary>
/// The state and connection of one <c>EventSource</c> (HTML Standard §9.2).
/// Members other than the network loop run on the page's script thread.
/// </summary>
public sealed class ScriptEventSource
{
    private const int MaxRedirects = 20;

    // The standard leaves the initial reconnection time to the user agent and
    // suggests a few seconds.
    private const long DefaultReconnectionMs = 3000;

    private readonly StarlingUrl _url;
    private readonly CancellationTokenSource _closed = new();
    private EventSourceReadyState _state = EventSourceReadyState.Connecting;

    // Read and written only by the network loop.
    private long _reconnectionMs = DefaultReconnectionMs;

    private ScriptEventSource(StarlingUrl url, bool withCredentials)
    {
        _url = url;
        Url = url.ToString();
        WithCredentials = withCredentials;
    }

    /// <summary>The serialized, resolved stream URL.</summary>
    public string Url { get; }

    public bool WithCredentials { get; }

    public ushort ReadyState => (ushort)_state;

    /// <summary>Parses <paramref name="url"/> against <paramref name="baseUrl"/>.
    /// The error is the message of the <c>SyntaxError</c> the constructor throws.</summary>
    public static Result<ScriptEventSource, string> Create(string url, StarlingUrl? baseUrl, bool withCredentials)
    {
        ArgumentNullException.ThrowIfNull(url);
        var parsed = UrlParser.Parse(url, baseUrl);
        return parsed.IsOk
            ? Result<ScriptEventSource, string>.Ok(new ScriptEventSource(parsed.Value, withCredentials))
            : Result<ScriptEventSource, string>.Err($"The URL '{url}' is invalid.");
    }

    /// <summary>Starts fetching the stream. <paramref name="dispatch"/> runs in
    /// posted tasks and fires the event on the script object.</summary>
    public void Connect(ScriptTaskHost host, Action<EventSourceEvent> dispatch)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dispatch);
        var token = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token, host.Lifetime).Token;
        _ = Task.Run(() => RunAsync(host, dispatch, token), CancellationToken.None);
    }

    /// <summary><c>close()</c>: stops the fetch and any reconnection. Tasks
    /// already queued fire nothing.</summary>
    public void Close()
    {
        _state = EventSourceReadyState.Closed;
        _closed.Cancel();
    }

    private async Task RunAsync(ScriptTaskHost host, Action<EventSourceEvent> dispatch, CancellationToken ct)
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        var buffer = new byte[8192];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Opened? opened;
                using (host.TrackPending())
                {
                    opened = await OpenAsync(host.Client, parser.LastEventId, ct).ConfigureAwait(false);
                    if (opened is null)
                    {
                        PostReestablish(host, dispatch);
                    }
                    else if (!opened.IsEventStream)
                    {
                        await opened.Response.DisposeAsync().ConfigureAwait(false);
                        PostFail(host, dispatch);
                        return;
                    }
                    else
                    {
                        PostAnnounce(host, dispatch);
                    }
                }

                if (opened is not null)
                {
                    await ReadStreamAsync(opened, parser, items, buffer, host, dispatch, ct).ConfigureAwait(false);
                    parser.EndOfStream();
                    PostReestablish(host, dispatch);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(_reconnectionMs), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
            // The page disposed its client during teardown.
        }
    }

    /// <summary>Reads one response to its end and posts each event.</summary>
    private async Task ReadStreamAsync(Opened opened, EventStreamParser parser, List<EventStreamItem> items, byte[] buffer,
        ScriptTaskHost host, Action<EventSourceEvent> dispatch, CancellationToken ct)
    {
        await using (opened.Response.ConfigureAwait(false))
        {
            try
            {
                int read;
                while ((read = await opened.Response.Body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    parser.Feed(buffer.AsSpan(0, read), items);
                    foreach (var item in items)
                    {
                        if (item is EventStreamItem.Retry retry)
                        {
                            _reconnectionMs = retry.Milliseconds;
                        }
                        else if (item is EventStreamItem.Message message)
                        {
                            var ev = new EventSourceEvent.Message(message.Type, message.Data, message.LastEventId, opened.Origin);
                            host.PostTask(() =>
                            {
                                if (_state != EventSourceReadyState.Closed)
                                {
                                    dispatch(ev);
                                }
                            });
                        }
                    }

                    items.Clear();
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                // A dropped connection reestablishes like the end of the stream.
            }
        }
    }

    private void PostAnnounce(ScriptTaskHost host, Action<EventSourceEvent> dispatch) => host.PostTask(() =>
    {
        if (_state == EventSourceReadyState.Closed)
        {
            return;
        }

        _state = EventSourceReadyState.Open;
        dispatch(new EventSourceEvent.Opened());
    });

    private void PostReestablish(ScriptTaskHost host, Action<EventSourceEvent> dispatch) => host.PostTask(() =>
    {
        if (_state == EventSourceReadyState.Closed)
        {
            return;
        }

        _state = EventSourceReadyState.Connecting;
        dispatch(new EventSourceEvent.Errored());
    });

    private void PostFail(ScriptTaskHost host, Action<EventSourceEvent> dispatch) => host.PostTask(() =>
    {
        if (_state == EventSourceReadyState.Closed)
        {
            return;
        }

        _state = EventSourceReadyState.Closed;
        dispatch(new EventSourceEvent.Errored());
    });

    private sealed record Opened(HttpStreamResponse Response, string Origin, bool IsEventStream);

    /// <summary>Fetches the stream and follows redirects. Returns null for a
    /// network error.</summary>
    private async Task<Opened?> OpenAsync(StarlingHttpClient client, string lastEventId, CancellationToken ct)
    {
        var url = _url;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var headers = new HttpHeaders();
            headers.Set("Accept", "text/event-stream");
            if (lastEventId.Length > 0)
            {
                headers.Set("Last-Event-ID", lastEventId);
            }

            var result = await client.OpenStreamAsync(HttpRequest.Get(url, headers), ct).ConfigureAwait(false);
            if (result.IsErr)
            {
                return null;
            }

            var response = result.Value;
            if (response.StatusCode is 301 or 302 or 303 or 307 or 308
                && response.Headers.Get("Location") is { } location
                && UrlParser.Parse(location, url) is { IsOk: true } next)
            {
                await response.DisposeAsync().ConfigureAwait(false);
                url = next.Value;
                continue;
            }

            var isEventStream = response.StatusCode == 200 && IsEventStreamType(response.Headers.Get("Content-Type"));
            return new Opened(response, UrlComponents.Origin(url), isEventStream);
        }

        return null;
    }

    private static bool IsEventStreamType(string? contentType)
    {
        if (contentType is null)
        {
            return false;
        }

        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        var essence = (semicolon < 0 ? contentType : contentType[..semicolon]).Trim(' ', '\t', '\r', '\n');
        return essence.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase);
    }
}
