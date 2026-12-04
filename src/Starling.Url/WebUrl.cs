// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

namespace Starling.Url;

public sealed class InvalidWebUrlException : FormatException
{
    public InvalidWebUrlException() : base("Invalid URL") { }
    public InvalidWebUrlException(string message) : base(message) { }
    public InvalidWebUrlException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class WebUrl
{
    private Uri _uri;

    public WebUrl(string input, string? baseUrl)
        : this(Parse(input, baseUrl))
    {
    }

    private WebUrl(Uri uri)
    {
        _uri = uri;
        SearchParams = new UrlSearchParams(_uri.Query);
        SearchParams.Changed += query => Mutate(b => b.Query = query);
    }

    /// <summary>URL §6.1 <c>URL.parse()</c>: the parsed URL, or null where the
    /// constructor would throw.</summary>
    public static WebUrl? TryParse(string input, string? baseUrl) =>
        TryParseUri(input, baseUrl) is { } uri ? new WebUrl(uri) : null;

    /// <summary>URL §6.1 <c>URL.canParse()</c>.</summary>
    public static bool CanParse(string input, string? baseUrl) => TryParseUri(input, baseUrl) is not null;

    public UrlSearchParams SearchParams
    {
        get;
    }

    public string Href
    {
        get => _uri.AbsoluteUri;
        set
        {
            _uri = Parse(value, null);
            SyncSearchParams();
        }
    }

    public string Origin => $"{_uri.Scheme}://{Host}";
    public string Protocol
    {
        get => _uri.Scheme + ":";
        set => Mutate(b => b.Scheme = value.TrimEnd(':'));
    }

    public string Host
    {
        get => _uri.IsDefaultPort ? _uri.Host : _uri.Host + ":" + Port;
        set
        {
            var parts = value.Split(':', 2);
            Mutate(b =>
            {
                b.Host = parts[0];
                if (parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                {
                    b.Port = port;
                }
            });
        }
    }

    public string Hostname
    {
        get => _uri.Host;
        set => Mutate(b => b.Host = value);
    }

    public string Port
    {
        get => _uri.IsDefaultPort ? "" : _uri.Port.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (value.Length == 0)
            {
                Mutate(b => b.Port = -1);
            }
            else if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 0 and <= 65535)
            {
                Mutate(b => b.Port = port);
            }
        }
    }

    public string Pathname
    {
        get => _uri.AbsolutePath;
        set => Mutate(b => b.Path = value.Length == 0 || value[0] == '/' ? value : "/" + value);
    }

    public string Search
    {
        get => _uri.Query;
        set
        {
            Mutate(b => b.Query = value);
            SyncSearchParams();
        }
    }

    public string Hash
    {
        get => _uri.Fragment;
        set => Mutate(b => b.Fragment = value.TrimStart('#'));
    }

    public string ToJSON() => Href;

    private static Uri Parse(string input, string? baseUrl) =>
        TryParseUri(input, baseUrl) ?? throw new InvalidWebUrlException();

    private static Uri? TryParseUri(string input, string? baseUrl)
    {
        // System.Uri reads a leading slash as a local file path. In a URL it is a
        // relative reference, which needs a base and cannot be one.
        if (baseUrl is null && !IsRootedPath(input) && Uri.TryCreate(input, UriKind.Absolute, out var absolute))
        {
            return absolute;
        }

        if (baseUrl is not null && !IsRootedPath(baseUrl)
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var parent) && Uri.TryCreate(parent, input, out var relative))
        {
            return relative;
        }

        return null;
    }

    private static bool IsRootedPath(string value) => value.AsSpan().TrimStart().StartsWith('/');

    private void SyncSearchParams() => SearchParams.ReplaceQuery(_uri.Query.Length == 0 ? "" : _uri.Query[1..]);

    private void Mutate(Action<UriBuilder> change)
    {
        var builder = new UriBuilder(_uri);
        change(builder);
        _uri = builder.Uri;
    }
}
