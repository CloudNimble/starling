// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Dom;
using Starling.Net;
using Starling.Net.Csp;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

/// <summary>The document a subresource is fetched for.</summary>
/// <param name="Url">The document's URL. Only a <c>file:</c> document reads <c>file:</c> URLs.</param>
/// <param name="Origin">The document's one origin record, so an opaque origin matches only itself.</param>
/// <param name="Csp">The document's CSP list, which every fetch checks.</param>
internal sealed record FetchClient(StarlingUrl Url, Origin Origin, CspList Csp);

/// <summary>A subresource response body.</summary>
/// <param name="Bytes">The body, at most <see cref="SubresourceFetch.MaxResponseBytes"/> long.</param>
/// <param name="ContentType">The Content-Type header, or null without one.</param>
/// <param name="CorsSameOrigin">False when the response was opaque.</param>
/// <param name="Url">The response's URL, after redirects. Relative URLs in the body resolve against it.</param>
internal sealed record SubresourceBody(byte[] Bytes, string? ContentType, bool CorsSameOrigin, StarlingUrl Url);

/// <summary>
/// The one fetch path for a document's style sheets, scripts and fonts. It
/// follows the Fetch Standard's per-hop redirect and CORS rules through
/// <see cref="StarlingHttpClient.FetchSubresourceAsync"/>, caps the response
/// size, and reads <c>file:</c> URLs only for a <c>file:</c> document.
/// </summary>
internal static class SubresourceFetch
{
    public const int MaxResponseBytes = 64 * 1024 * 1024;

    public const string CspBlocked = CspList.BlockedMessage;

    /// <summary>The metadata of a request an element starts: its nonce, and
    /// <see cref="ParserMetadata.None"/>, which only scripts read.</summary>
    public static RequestMetadata MetadataOf(Element element, RequestDestination destination) =>
        new(destination, ReflectedAttributes.GetNonce(element), ParserMetadata.None);

    /// <summary>The policies that govern a request <paramref name="element"/> starts.</summary>
    public static FetchClient ClientFor(FetchClient client, Element element) =>
        Js.Hosting.DocumentCsp.ForElement(element) is { } csp && !ReferenceEquals(csp, client.Csp) ? client with { Csp = csp } : client;

    /// <summary>The state of an element's <c>crossorigin</c> attribute.</summary>
    public static CorsSettings ModeOf(Element element) => CorsSettingsAttribute.Parse(element.GetAttribute("crossorigin"));

    /// <summary>The Content Security Policy request check for a response that
    /// a fetcher's cache already holds: the request URL, then the cached
    /// response URL as the target of a redirect.</summary>
    public static bool BlockedForCachedResponse(FetchClient client, RequestMetadata metadata, StarlingUrl url, StarlingUrl responseUrl) =>
        client.Csp.BlocksRequest(metadata, "", url, url, 0)
        || (responseUrl != url && client.Csp.BlocksRequest(metadata, "", url, responseUrl, 1));

    public static async Task<Result<SubresourceBody, string>> FetchAsync(
        Func<StarlingHttpClient> http, StarlingUrl url, FetchClient client, CorsSettings mode, string accept,
        RequestMetadata metadata, CancellationToken ct)
    {
        // [Fetch] main fetch checks CSP before it answers a data: or file: URL too.
        if ((url.IsData || url.IsFile) && client.Csp.BlocksRequest(metadata, "", url, url, 0))
        {
            return Result<SubresourceBody, string>.Err(CspBlocked);
        }

        if (url.IsData)
        {
            return DataUrl.TryDecode(url, out var payload) && payload.Bytes.Length <= MaxResponseBytes
                ? Result<SubresourceBody, string>.Ok(new SubresourceBody(payload.Bytes, payload.MediaType, true, url))
                : Result<SubresourceBody, string>.Err("The data: URL is malformed or too large.");
        }

        if (url.IsFile)
        {
            return await ReadFileAsync(url, client.Url, mode, ct).ConfigureAwait(false);
        }

        if (!url.IsHttp && !url.IsHttps && !url.IsBlob)
        {
            return Result<SubresourceBody, string>.Err($"The {url.Scheme}: scheme cannot be fetched.");
        }

        var headers = new HttpHeaders();
        headers.Set("Accept", accept);
        var request = new NetworkRequest
        {
            Method = "GET",
            Url = url,
            BlobUrlEntry = null,
            Headers = headers,
            Body = null,
            Origin = client.Origin,
            Referrer = client.Url is { IsHttp: true } or { IsHttps: true } ? client.Url : null,
            ReferrerPolicy = ReferrerPolicy.Unset,
            Mode = mode == CorsSettings.NoCors ? RequestMode.NoCors : RequestMode.Cors,
            Credentials = mode == CorsSettings.Anonymous ? RequestCredentials.SameOrigin : RequestCredentials.Include,
            Redirect = RequestRedirect.Follow,
            Cache = RequestCache.Default,
            Integrity = "",
            UnsafeRequest = false,
            Metadata = metadata,
            Csp = client.Csp,
        };
        var response = await http().FetchSubresourceAsync(request, MaxResponseBytes, ct).ConfigureAwait(false);
        if (response.IsErr)
        {
            return Result<SubresourceBody, string>.Err(response.Error.Message);
        }

        if (response.Value.Status is < 200 or >= 300)
        {
            return Result<SubresourceBody, string>.Err($"HTTP {response.Value.Status}");
        }

        return Result<SubresourceBody, string>.Ok(
            new SubresourceBody(response.Value.Body, response.Value.ContentType, response.Value.Type != ResponseType.Opaque, response.Value.Url));
    }

    private static async Task<Result<SubresourceBody, string>> ReadFileAsync(StarlingUrl url, StarlingUrl documentUrl, CorsSettings mode, CancellationToken ct)
    {
        // Fetch §4.3 leaves file: to the implementation: only a page loaded from a file reads files.
        if (!documentUrl.IsFile)
        {
            return Result<SubresourceBody, string>.Err("A page that is not a local file cannot read local files.");
        }

        // A file: document has an opaque origin, so a CORS request for a file
        // never passes. It fails before the file system is touched.
        if (mode != CorsSettings.NoCors)
        {
            return Result<SubresourceBody, string>.Err("A CORS request for a local file always fails.");
        }

        var info = new FileInfo(url.ToFileSystemPath());
        if (!info.Exists)
        {
            return Result<SubresourceBody, string>.Err($"{info.FullName} does not exist.");
        }

        if (info.Length > MaxResponseBytes)
        {
            return Result<SubresourceBody, string>.Err($"{info.FullName} is larger than {MaxResponseBytes} bytes.");
        }

        try
        {
            return Result<SubresourceBody, string>.Ok(
                new SubresourceBody(await File.ReadAllBytesAsync(info.FullName, ct).ConfigureAwait(false), null, false, url));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<SubresourceBody, string>.Err(ex.Message);
        }
    }
}
