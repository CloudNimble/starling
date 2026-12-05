// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Url;

namespace Starling.Net.Http;

/// <summary>The implementation type of <c>XMLHttpRequestEventTarget</c>, the
/// shared base of a request and its upload object.</summary>
public abstract class XhrEventTarget;

/// <summary>[XHR] <c>XMLHttpRequestUpload</c>: the target of upload progress events.</summary>
public sealed class XhrUpload : XhrEventTarget;

public sealed class XhrRequest : XhrEventTarget
{
    private enum State
    {
        Unsent, Opened, HeadersReceived, Loading, Done
    }

    private State _state;
    private HttpHeaders _requestHeaders = new();
    private HttpHeaders _responseHeaders = new();

    public string Method { get; private set; } = "GET";
    public string RequestUrl { get; private set; } = "";
    public int ReadyState => (int)_state;
    public bool IsOpened => _state == State.Opened;
    public int Status
    {
        get; private set;
    }
    public string StatusText { get; private set; } = "";
    public string ResponseURL { get; private set; } = "";
    public string ResponseText { get; private set; } = "";
    public ReadOnlyMemory<byte> ResponseBytes
    {
        get; private set;
    }
    public string ResponseType { get; set; } = "";
    public bool Aborted
    {
        get; private set;
    }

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

    public void Open(string method, string input, string? baseUrl)
    {
        var parent = baseUrl is null ? null : UrlParser.Parse(baseUrl).Match(url => url, _ => (Url.Url?)null);
        var parsed = UrlParser.Parse(input, parent);
        RequestUrl = parsed.IsOk ? parsed.Value.ToString() : input;
        Method = method.ToUpperInvariant();
        _requestHeaders = new();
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

    /// <summary>[XHR] <c>send()</c> steps 7 and 8: an empty body has nothing to upload.</summary>
    public void BeginSend(int bodyLength)
    {
        RequestBodyLength = bodyLength;
        UploadComplete = bodyLength == 0;
        Sending = true;
    }

    /// <summary>[XHR] "process request end-of-body": the whole body was sent.</summary>
    public void CompleteUpload() => UploadComplete = true;

    public bool TrySetRequestHeader(string name, string value)
    {
        if (!IsOpened)
        {
            return false;
        }

        _requestHeaders.Append(name, value);
        return true;
    }
    public string? GetResponseHeader(string name) => _responseHeaders.GetFirst(name);

    public string GetAllResponseHeaders()
    {
        var text = new StringBuilder();
        foreach (var (name, value) in _responseHeaders)
        {
            text.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        return text.ToString();
    }

    public HttpRequest? ToWire(ReadOnlyMemory<byte> body)
    {
        var url = UrlParser.Parse(RequestUrl);
        return url.IsOk ? new HttpRequest(Method, url.Value, _requestHeaders.Clone(), body) : null;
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

    /// <summary>Takes the response. Calls <paramref name="stateChanged"/> after the
    /// headers-received and loading states, and <paramref name="beforeDone"/>
    /// before the done state, where the final progress event fires.</summary>
    public void Receive(HttpResponse response, Action stateChanged, Action beforeDone)
    {
        Status = response.StatusCode;
        StatusText = response.ReasonPhrase ?? "";
        ResponseURL = RequestUrl;
        _responseHeaders = response.Headers;
        ResponseBytes = response.Body.ToArray();
        ResponseText = Encoding.UTF8.GetString(ResponseBytes.Span);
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
