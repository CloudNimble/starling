// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Common.Encoding;
using Starling.Net.Csp;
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

    /// <summary>Fetches a frame's classic script as UTF-8 text. Null when
    /// <paramref name="csp"/> blocks the request.</summary>
    public static async Task<(string Body, string ContentType)?> FetchAsync(
        StarlingHttpClient? http, string url, RequestMetadata metadata, CspList csp, CancellationToken cancellationToken)
    {
        if (await FetchBytesAsync(http, url, metadata, csp, cancellationToken).ConfigureAwait(false) is not { } fetched)
        {
            return null;
        }

        return (Encoding.UTF8.GetString(fetched.Body.Span), fetched.ContentType);
    }

    /// <summary>Fetches a frame's document for a container whose policies are
    /// <paramref name="csp"/>, and decodes it with the encoding that HTML
    /// encoding sniffing selects. Null when <paramref name="csp"/> blocks the
    /// request.</summary>
    public static async Task<FrameDocument?> FetchDocumentAsync(
        StarlingHttpClient? http, string url, RequestDestination destination, CspList csp, CancellationToken cancellationToken)
    {
        if (await FetchBytesAsync(http, url, RequestMetadata.ScriptApi(destination), csp, cancellationToken).ConfigureAwait(false) is not { } fetched)
        {
            return null;
        }

        return new FrameDocument(HtmlEncodingSniffer.Decode(fetched.ContentType, fetched.Body.Span), fetched.ContentType, fetched.Headers);
    }

    private sealed record FetchedBytes(ReadOnlyMemory<byte> Body, string ContentType, HttpHeaders? Headers);

    // SendAsync does not follow redirects, so the request URL is the only URL to check.
    private static async Task<FetchedBytes?> FetchBytesAsync(
        StarlingHttpClient? http, string url, RequestMetadata metadata, CspList csp, CancellationToken cancellationToken)
    {
        var parsed = UrlParser.Parse(url);
        if (parsed.IsErr)
        {
            throw new IOException($"subframe URL parse failed: {parsed.Error}");
        }

        if (csp.BlocksRequest(metadata, "", parsed.Value, parsed.Value, 0))
        {
            return null;
        }

        if (parsed.Value.IsFile)
        {
            var path = parsed.Value.ToFileSystemPath();
            return new FetchedBytes(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), GuessTypeFromExt(path), null);
        }

        if (http is null)
        {
            throw new InvalidOperationException("subframe fetch requires an HTTP client on the parent realm");
        }

        var req = HttpRequest.Get(parsed.Value);
        var res = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (res.IsErr)
        {
            throw new IOException($"subframe fetch failed: {res.Error}");
        }

        var resp = res.Value;
        return new FetchedBytes(resp.Body, resp.Headers.GetFirst("content-type") ?? "text/html", resp.Headers);
    }

    /// <summary>A frame's fetched document. <see cref="Headers"/> is null for a file.</summary>
    public sealed record FrameDocument(DecodedHtml Document, string ContentType, HttpHeaders? Headers)
    {
        /// <summary>The values of the response's <c>X-Frame-Options</c> headers.</summary>
        public IReadOnlyList<string> XFrameOptions => Headers?.GetAll("x-frame-options") ?? [];

        /// <summary>The policies the response's CSP headers deliver.</summary>
        public System.Collections.Immutable.ImmutableArray<ContentSecurityPolicy> Policies =>
            Headers is null ? [] : CspList.PoliciesOf(Headers);
    }

    private static string GuessTypeFromExt(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xml" => "application/xml",
        ".xhtml" or ".xht" => "application/xhtml+xml",
        _ => "text/html",
    };
}
