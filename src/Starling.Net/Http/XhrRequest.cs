// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Net.Fetch;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.Http;

/// <summary>The state of an <c>XMLHttpRequest</c> (XHR Standard §3).</summary>
public sealed class XhrRequest
{
    private enum State
    {
        Unsent, Opened, HeadersReceived, Loading, Done
    }

    private State _state;
    private HttpHeaders _requestHeaders = new() { Guard = HeadersGuard.Request };
    private HttpHeaders _responseHeaders = new();

    /// <summary>The normalized method <see cref="Open"/> received.</summary>
    public string Method { get; private set; } = "GET";

    public StarlingUrl? Url { get; private set; }

    public string RequestUrl => Url?.ToString() ?? "";

    public int ReadyState => (int)_state;

    public bool IsOpened => _state == State.Opened;

    /// <summary>The send() flag: set from <c>send()</c> until the response
    /// or a network error arrives.</summary>
    public bool Sending { get; private set; }

    public bool WithCredentials { get; private set; }

    public int Status { get; private set; }

    public string StatusText { get; private set; } = "";

    /// <summary>The response URL without its fragment; empty before a response.</summary>
    public string ResponseURL { get; private set; } = "";

    public string ResponseText { get; private set; } = "";

    public ReadOnlyMemory<byte> ResponseBytes { get; private set; }

    public string ResponseType { get; set; } = "";

    public bool Aborted { get; private set; }

    /// <summary>The author request headers. Forbidden request-headers are not in it.</summary>
    public HttpHeaders RequestHeaders => _requestHeaders;

    /// <summary>The <c>open()</c> steps after the method and URL are valid.</summary>
    public void Open(string normalizedMethod, StarlingUrl url)
    {
        Url = url;
        Method = normalizedMethod;
        _requestHeaders = new() { Guard = HeadersGuard.Request };
        _responseHeaders = new();
        Aborted = false;
        Sending = false;
        Status = 0;
        StatusText = "";
        ResponseText = "";
        ResponseURL = "";
        ResponseBytes = default;
        _state = State.Opened;
    }

    /// <summary>False when the state is not OPENED or a send is in progress.
    /// A forbidden request-header is ignored; repeated names are combined.</summary>
    public bool TrySetRequestHeader(string name, string value)
    {
        if (!IsOpened || Sending)
        {
            return false;
        }

        _requestHeaders.Append(name, value);
        if (_requestHeaders.Get(name) is { } combined)
        {
            _requestHeaders.Set(name, combined);
        }

        return true;
    }

    /// <summary>False when the state is past OPENED or a send is in progress.</summary>
    public bool TrySetWithCredentials(bool value)
    {
        if (_state is not (State.Unsent or State.Opened) || Sending)
        {
            return false;
        }

        WithCredentials = value;
        return true;
    }

    /// <summary>The <c>send()</c> flag goes up; false when the state is not
    /// OPENED or a send is in progress.</summary>
    public bool TryStartSend()
    {
        if (!IsOpened || Sending)
        {
            return false;
        }

        Sending = true;
        return true;
    }

    public string? GetResponseHeader(string name) => _responseHeaders.Get(name);

    /// <summary>The header list sorted and combined, with lower-case names, one
    /// <c>name: value</c> line per name.</summary>
    public string GetAllResponseHeaders()
    {
        var text = new StringBuilder();
        foreach (var name in _responseHeaders.Select(h => h.Key.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal))
        {
            text.Append(name).Append(": ").Append(_responseHeaders.Get(name)).Append("\r\n");
        }

        return text.ToString();
    }

    public bool Abort()
    {
        Aborted = true;
        Sending = false;
        if (_state is State.Unsent or State.Done)
        {
            return false;
        }

        _state = State.Done;
        return true;
    }

    /// <summary>A network error: the response is empty.</summary>
    public void Fail()
    {
        Sending = false;
        Status = 0;
        StatusText = "";
        _responseHeaders = new();
        _state = State.Done;
    }

    /// <summary>The whole response arrived. Calls <paramref name="stateChanged"/>
    /// at each state the XHR Standard fires <c>readystatechange</c> for.</summary>
    public void Receive(NetworkResponse response, ReadOnlyMemory<byte> body, Action stateChanged)
    {
        Sending = false;
        Status = response.Status;
        StatusText = response.StatusText;
        ResponseURL = response.Url is { } url ? (url with { Fragment = null }).ToString() : "";
        _responseHeaders = response.Headers;
        ResponseBytes = body;
        ResponseText = Encoding.UTF8.GetString(body.Span);
        _state = State.HeadersReceived;
        stateChanged();
        _state = State.Loading;
        stateChanged();
        _state = State.Done;
        stateChanged();
    }

    public void OverrideMimeType(string mime)
    {
    }
}
