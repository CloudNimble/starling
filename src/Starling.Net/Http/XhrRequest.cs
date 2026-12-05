// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Net.Fetch;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net.Http;

/// <summary>The implementation type of <c>XMLHttpRequestEventTarget</c>, the
/// shared base of a request and its upload object.</summary>
public abstract class XhrEventTarget;

/// <summary>[XHR] <c>XMLHttpRequestUpload</c>: the target of upload progress events.</summary>
public sealed class XhrUpload : XhrEventTarget;

/// <summary>The state of an <c>XMLHttpRequest</c> (XHR Standard §3).</summary>
public sealed class XhrRequest : XhrEventTarget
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

    public bool WithCredentials { get; private set; }

    public int Status { get; private set; }

    public string StatusText { get; private set; } = "";

    /// <summary>The response URL without its fragment; empty before a response.</summary>
    public string ResponseURL { get; private set; } = "";

    public string ResponseText { get; private set; } = "";

    public ReadOnlyMemory<byte> ResponseBytes { get; private set; }

    public string ResponseType { get; set; } = "";

    public bool Aborted { get; private set; }

    /// <summary>[SameObject] <c>upload</c>.</summary>
    public XhrUpload Upload { get; } = new();

    /// <summary>[XHR] <c>timeout</c> in milliseconds; 0 means none. The int holds
    /// all 32 bits of the <c>unsigned long</c>.</summary>
    public int Timeout { get; set; }

    /// <summary>[XHR] the send flag: <c>send()</c> started a request that has not ended.</summary>
    public bool Sending { get; private set; }

    /// <summary>[XHR] the upload complete flag.</summary>
    public bool UploadComplete { get; private set; }

    /// <summary>Byte length of the body passed to <c>send()</c>.</summary>
    public int RequestBodyLength { get; private set; }

    /// <summary>[XHR] "extract length" of the response headers, or 0 when the
    /// response has no valid Content-Length.</summary>
    public long ResponseLength =>
        long.TryParse(_responseHeaders.GetFirst("Content-Length"), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var length) ? length : 0;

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
        Status = 0;
        StatusText = "";
        ResponseText = "";
        ResponseURL = "";
        ResponseBytes = default;
        Sending = false;
        UploadComplete = false;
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

    /// <summary>[XHR] <c>send()</c> steps 7 and 8: an empty body has nothing to upload.</summary>
    public void BeginSend(int bodyLength)
    {
        RequestBodyLength = bodyLength;
        UploadComplete = bodyLength == 0;
        Sending = true;
    }

    /// <summary>[XHR] "process request end-of-body": the whole body was sent.</summary>
    public void CompleteUpload() => UploadComplete = true;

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

    /// <summary>[XHR] <c>abort()</c>. Returns true when the request error steps
    /// apply: a sent request, or one that has headers or is loading. The state
    /// then ends as unsent, as it does for a done request.</summary>
    public bool Abort()
    {
        Aborted = true;
        var active = (_state == State.Opened && Sending) || _state is State.HeadersReceived or State.Loading;
        if (active)
        {
            Fail();
        }

        return active;
    }

    /// <summary>Called after the abort events have fired.</summary>
    public void ResetAfterAbort()
    {
        if (_state == State.Done)
        {
            _state = State.Unsent;
        }
    }

    /// <summary>[XHR] the request error steps: the response is a network error.</summary>
    public void Fail()
    {
        Status = 0;
        StatusText = "";
        ResponseText = "";
        ResponseBytes = default;
        _responseHeaders = new();
        UploadComplete = true;
        Sending = false;
        _state = State.Done;
    }

    /// <summary>Takes the whole response. Calls <paramref name="stateChanged"/>
    /// after the headers-received and loading states, and
    /// <paramref name="beforeDone"/> before the done state, where the final
    /// progress event fires.</summary>
    public void Receive(NetworkResponse response, ReadOnlyMemory<byte> body, Action stateChanged, Action beforeDone)
    {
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
        beforeDone();
        _state = State.Done;
        Sending = false;
        stateChanged();
    }

    public void OverrideMimeType(string mime)
    {
    }
}
