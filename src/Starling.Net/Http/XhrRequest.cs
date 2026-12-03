// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Url;

namespace Starling.Net.Http;

public sealed class XhrRequest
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
        _state = State.Opened;
    }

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

    public bool Abort()
    {
        Aborted = true;
        if (_state is State.Unsent or State.Done)
        {
            return false;
        }

        _state = State.Done;
        return true;
    }

    public void Fail()
    {
        Status = 0;
        _state = State.Done;
    }

    public void Receive(HttpResponse response, Action stateChanged)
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
        _state = State.Done;
        stateChanged();
    }

    public void OverrideMimeType(string mime)
    {
    }
}
