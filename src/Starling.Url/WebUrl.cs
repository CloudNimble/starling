// SPDX-License-Identifier: Apache-2.0
namespace Starling.Url;

public sealed class InvalidWebUrlException : FormatException
{
    public InvalidWebUrlException() : base("Invalid URL") { }
    public InvalidWebUrlException(string message) : base(message) { }
    public InvalidWebUrlException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>URL §6.1 <c>URL</c>: a parsed URL and its query object.</summary>
public sealed class WebUrl
{
    private Url _url;

    /// <summary>Parses <paramref name="input"/> against <paramref name="baseUrl"/>.
    /// Throws <see cref="InvalidWebUrlException"/> when either fails to parse.</summary>
    public WebUrl(string input, string? baseUrl)
        : this(TryParseUrl(input, baseUrl) ?? throw new InvalidWebUrlException())
    {
    }

    private WebUrl(Url url)
    {
        _url = url;
        SearchParams = new UrlSearchParams(url.Query ?? "");
        SearchParams.Changed += QueryObjectChanged;
    }

    /// <summary>URL §6.1 <c>URL.parse()</c>: the parsed URL, or null where the
    /// constructor would throw.</summary>
    public static WebUrl? TryParse(string input, string? baseUrl) =>
        TryParseUrl(input, baseUrl) is { } url ? new WebUrl(url) : null;

    /// <summary>URL §6.1 <c>URL.canParse()</c>.</summary>
    public static bool CanParse(string input, string? baseUrl) => TryParseUrl(input, baseUrl) is not null;

    public UrlSearchParams SearchParams { get; }

    /// <summary>The serialized URL. Setting a string that does not parse throws
    /// <see cref="InvalidWebUrlException"/>.</summary>
    public string Href
    {
        get => _url.ToString();
        set
        {
            _url = TryParseUrl(value, null) ?? throw new InvalidWebUrlException();
            SyncSearchParams();
        }
    }

    public string Origin => UrlComponents.SerializedOrigin(_url);

    public string Protocol
    {
        get => UrlComponents.Protocol(_url);
        set => Change(UrlComponents.SetProtocol(_url, value));
    }

    public string Username
    {
        get => _url.Username ?? "";
        set => Change(UrlComponents.SetUsername(_url, value));
    }

    public string Password
    {
        get => _url.Password ?? "";
        set => Change(UrlComponents.SetPassword(_url, value));
    }

    public string Host
    {
        get => UrlComponents.Host(_url);
        set => Change(UrlComponents.SetHost(_url, value));
    }

    public string Hostname
    {
        get => _url.Host ?? "";
        set => Change(UrlComponents.SetHostname(_url, value));
    }

    public string Port
    {
        get => UrlComponents.Port(_url);
        set => Change(UrlComponents.SetPort(_url, value));
    }

    public string Pathname
    {
        get => _url.Path;
        set => Change(UrlComponents.SetPathname(_url, value));
    }

    public string Search
    {
        get => UrlComponents.Search(_url);
        set
        {
            Change(UrlComponents.SetSearch(_url, value));
            SyncSearchParams();
        }
    }

    public string Hash
    {
        get => UrlComponents.Hash(_url);
        set => Change(UrlComponents.SetHash(_url, value));
    }

    public string ToJSON() => Href;

    private static Url? TryParseUrl(string input, string? baseUrl)
    {
        Url? parent = null;
        if (baseUrl is not null)
        {
            if (UrlParser.Parse(baseUrl) is not { IsOk: true } parsedBase)
            {
                return null;
            }

            parent = parsedBase.Value;
        }

        return UrlParser.Parse(input, parent) is { IsOk: true } parsed ? parsed.Value : null;
    }

    // A setter leaves the URL unchanged when the standard says to return.
    private void Change(Url? changed)
    {
        if (changed is not null)
        {
            _url = changed;
        }
    }

    private void SyncSearchParams() => SearchParams.ReplaceQuery(_url.Query ?? "");

    // URL §6.2 "update": the query object's serialization, or no query when empty.
    private void QueryObjectChanged(string query) => _url = _url with { Query = query.Length == 0 ? null : query };
}
