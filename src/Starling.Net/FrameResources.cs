// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Net.Http;
using Starling.Url;

namespace Starling.Net;

public static class FrameResources
{
    public static string ResolveUrl(string baseUrl, string href)
    {
        // Resolve against the base first: Uri otherwise treats a rooted Unix path as a file URL.
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var bu)
            && Uri.TryCreate(bu, href, out var combined))
        {
            return combined.ToString();
        }

        if (Uri.TryCreate(href, UriKind.Absolute, out var abs))
        {
            return abs.ToString();
        }

        return href;
    }

    public static async Task<(string Body, string ContentType)> FetchAsync(
        StarlingHttpClient? http, string url, CancellationToken cancellationToken)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "file")
        {
            var path = u.LocalPath;
            return (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), GuessTypeFromExt(path));
        }
        if (http is null)
        {
            throw new InvalidOperationException("subframe fetch requires an HTTP client on the parent realm");
        }

        var parsed = UrlParser.Parse(url);
        if (parsed.IsErr)
        {
            throw new IOException($"subframe URL parse failed: {parsed.Error}");
        }

        var req = HttpRequest.Get(parsed.Value);
        var res = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (res.IsErr)
        {
            throw new IOException($"subframe fetch failed: {res.Error}");
        }

        var resp = res.Value;
        var body = Encoding.UTF8.GetString(resp.Body.Span);
        return (body, resp.Headers.GetFirst("content-type") ?? "text/html");
    }

    private static string GuessTypeFromExt(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xml" => "application/xml",
        ".xhtml" or ".xht" => "application/xhtml+xml",
        _ => "text/html",
    };
}
