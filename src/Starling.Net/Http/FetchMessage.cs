// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Http;

public abstract class FetchMessage
{
    public required string Url
    {
        get; init;
    }
    public required HttpHeaders Headers
    {
        get; init;
    }
    public required ReadOnlyMemory<byte> BodyBytes
    {
        get; init;
    }
    public bool BodyUsed
    {
        get; private set;
    }

    public bool TryConsume()
    {
        if (BodyUsed)
        {
            return false;
        }

        BodyUsed = true;
        return true;
    }
}

public sealed class FetchRequest : FetchMessage
{
    public required string Method
    {
        get; init;
    }
    public required string Redirect
    {
        get; init;
    }
    public required string Mode
    {
        get; init;
    }
    public required string Credentials
    {
        get; init;
    }

    public static string ResolveUrl(string input, string? baseUrl)
    {
        if (Uri.TryCreate(input, UriKind.Absolute, out var absolute))
        {
            return absolute.ToString();
        }

        return baseUrl is not null && Uri.TryCreate(new Uri(baseUrl), input, out var combined) ? combined.ToString() : input;
    }

    public HttpRequest? ToWire()
    {
        var parsed = Starling.Url.UrlParser.Parse(Url);
        return parsed.IsOk ? new HttpRequest(Method, parsed.Value, Headers.Clone(), BodyBytes) : null;
    }
}

public sealed class FetchResponse : FetchMessage
{
    public required int Status
    {
        get; init;
    }
    public required string StatusText
    {
        get; init;
    }
    public required bool Redirected
    {
        get; init;
    }
    public bool Ok => Status is >= 200 and <= 299;
    public string Type => "basic";

    public WebFormData? ReadFormData() => Headers.Get("content-type")?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) == true
        ? WebFormData.Parse(System.Text.Encoding.UTF8.GetString(BodyBytes.Span)) : null;

    public FetchResponse? TryClone() => BodyUsed ? null : new FetchResponse
    {
        Status = Status,
        StatusText = StatusText,
        Headers = Headers.Clone(),
        BodyBytes = BodyBytes,
        Url = Url,
        Redirected = Redirected,
    };

    public static FetchResponse FromWire(HttpResponse wire, string finalUrl) => new()
    {
        Status = wire.StatusCode,
        StatusText = wire.ReasonPhrase ?? "",
        Headers = wire.Headers,
        BodyBytes = wire.Body.ToArray(),
        Url = finalUrl,
        Redirected = false,
    };

    public static FetchResponse FromFile(string url, string path, ReadOnlyMemory<byte> bytes)
    {
        var headers = new HttpHeaders();
        headers.Set("content-type", Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".css" => "text/css",
            ".html" or ".htm" => "text/html",
            ".js" or ".mjs" => "text/javascript",
            ".json" => "application/json",
            ".wasm" => "application/wasm",
            _ => "application/octet-stream",
        });
        return new FetchResponse { Status = 200, StatusText = "OK", Headers = headers, BodyBytes = bytes, Url = url, Redirected = false };
    }
}
