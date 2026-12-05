// SPDX-License-Identifier: Apache-2.0
using System.Collections.Immutable;
using Starling.Common;
using Starling.Net.Csp;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net;

/// <summary>The document a resource is fetched for.</summary>
/// <param name="Url">The document's URL. Only a <c>file:</c> document reads <c>file:</c> URLs.</param>
/// <param name="Origin">The document's one origin record, so an opaque origin matches only itself.</param>
/// <param name="Csp">The document's CSP list, which every fetch checks.</param>
public sealed record FetchClient(StarlingUrl Url, Origin Origin, CspList Csp);

/// <summary>A subresource response body.</summary>
/// <param name="Bytes">The body, at most <see cref="GuardedFetch.MaxResponseBytes"/> long.</param>
/// <param name="ContentType">The Content-Type header, or null without one.</param>
/// <param name="CorsSameOrigin">False when the response was opaque.</param>
/// <param name="Url">The response's URL, after redirects. Relative URLs in the body resolve against it.</param>
public sealed record SubresourceBody(byte[] Bytes, string? ContentType, bool CorsSameOrigin, StarlingUrl Url);

/// <summary>A frame's document response.</summary>
/// <param name="Bytes">The body, at most <see cref="GuardedFetch.MaxResponseBytes"/> long.</param>
/// <param name="ContentType">The Content-Type header, or the type that a file's extension implies.</param>
/// <param name="XFrameOptions">The values of the <c>X-Frame-Options</c> headers. Empty for a file.</param>
/// <param name="Url">The URL after redirects. The document takes its URL and origin from it.</param>
/// <param name="Policies">The policies that the final response's CSP headers deliver. Empty for a file.</param>
public sealed record DocumentBody(
    byte[] Bytes, string ContentType, IReadOnlyList<string> XFrameOptions, StarlingUrl Url, ImmutableArray<ContentSecurityPolicy> Policies);

/// <summary>
/// The one fetch path for what a document loads: its style sheets, scripts,
/// fonts, images and frame documents. Redirects follow the Fetch Standard's
/// per-hop rules, responses are capped at <see cref="MaxResponseBytes"/>,
/// the request timeout bounds the body, and only a <c>file:</c> document
/// reads <c>file:</c> URLs.
/// </summary>
public static class GuardedFetch
{
    public const int MaxResponseBytes = 64 * 1024 * 1024;

    /// <summary>Fetch §4.3 leaves <c>file:</c> to the implementation: only a
    /// document loaded from a file reads files.</summary>
    public static bool MayRead(StarlingUrl documentUrl, StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(documentUrl);
        ArgumentNullException.ThrowIfNull(url);
        return !url.IsFile || documentUrl.IsFile;
    }

    /// <summary>Fetches a subresource of <paramref name="client"/>'s document.</summary>
    /// <param name="http">Supplies the client for an HTTP(S) or <c>blob:</c> URL. Not called otherwise.</param>
    /// <param name="url">The resource's URL.</param>
    /// <param name="client">The document the resource is fetched for.</param>
    /// <param name="mode">The element's CORS settings.</param>
    /// <param name="accept">The <c>Accept</c> header.</param>
    /// <param name="metadata">The request's destination, nonce and parser metadata, for the CSP check.</param>
    /// <param name="ct">Cancels the fetch, which then throws <see cref="OperationCanceledException"/>.</param>
    public static async Task<Result<SubresourceBody, string>> FetchSubresourceAsync(
        Func<StarlingHttpClient> http, StarlingUrl url, FetchClient client, CorsSettings mode, string accept,
        RequestMetadata metadata, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(client);
        // [Fetch] main fetch checks CSP before it answers a data: or file: URL too.
        // The network path checks every hop itself.
        if ((url.IsData || url.IsFile) && client.Csp.BlocksRequest(metadata, "", url, url, 0))
        {
            return Result<SubresourceBody, string>.Err(CspList.BlockedMessage);
        }

        if (url.IsData)
        {
            return DataUrl.TryDecode(url, out var payload) && payload.Bytes.Length <= MaxResponseBytes
                ? Result<SubresourceBody, string>.Ok(new SubresourceBody(payload.Bytes, payload.MediaType, true, url))
                : Result<SubresourceBody, string>.Err("The data: URL is malformed or too large.");
        }

        if (url.IsFile)
        {
            // A file: document has an opaque origin, so a CORS request for a file
            // never passes. It fails before the file system is touched.
            if (MayRead(client.Url, url) && mode != CorsSettings.NoCors)
            {
                return Result<SubresourceBody, string>.Err("A CORS request for a local file always fails.");
            }

            var file = await ReadFileAsync(url, client.Url, MaxResponseBytes, ct).ConfigureAwait(false);
            return file.IsErr
                ? Result<SubresourceBody, string>.Err(file.Error)
                : Result<SubresourceBody, string>.Ok(new SubresourceBody(file.Value, null, false, url));
        }

        if (!url.IsHttp && !url.IsHttps && !url.IsBlob)
        {
            return Result<SubresourceBody, string>.Err($"The {url.Scheme}: scheme cannot be fetched.");
        }

        var request = Request(url, client, accept,
            mode == CorsSettings.NoCors ? RequestMode.NoCors : RequestMode.Cors,
            mode == CorsSettings.Anonymous ? RequestCredentials.SameOrigin : RequestCredentials.Include, metadata);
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

    /// <summary>Fetches the document of a frame in <paramref name="client"/>'s document.
    /// A response displays whatever its status. Every failure, a refused redirect
    /// included, is the same error.</summary>
    /// <param name="http">The client for an HTTP(S) or <c>blob:</c> URL, or null when the page has none.</param>
    /// <param name="url">The frame's URL.</param>
    /// <param name="client">The document that contains the frame, whose policies check every hop.</param>
    /// <param name="destination">The frame's request destination: <c>iframe</c> or <c>frame</c>.</param>
    /// <param name="ct">Cancels the fetch, which then throws <see cref="OperationCanceledException"/>.</param>
    public static async Task<Result<DocumentBody, string>> FetchDocumentAsync(
        StarlingHttpClient? http, StarlingUrl url, FetchClient client, RequestDestination destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(client);
        var metadata = RequestMetadata.ScriptApi(destination);
        if (url.IsFile)
        {
            if (client.Csp.BlocksRequest(metadata, "", url, url, 0))
            {
                return Result<DocumentBody, string>.Err(CspList.BlockedMessage);
            }

            var file = await ReadFileAsync(url, client.Url, MaxResponseBytes, ct).ConfigureAwait(false);
            return file.IsErr
                ? Result<DocumentBody, string>.Err(file.Error)
                : Result<DocumentBody, string>.Ok(new DocumentBody(file.Value, TypeFromExtension(url.ToFileSystemPath()), [], url, []));
        }

        if (!url.IsHttp && !url.IsHttps && !url.IsBlob)
        {
            return Result<DocumentBody, string>.Err($"A frame does not fetch a {url.Scheme}: URL.");
        }

        if (http is null)
        {
            return Result<DocumentBody, string>.Err("The page has no HTTP client.");
        }

        var request = Request(url, client, "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            RequestMode.Navigate, RequestCredentials.Include, metadata);
        var response = await http.FetchDocumentAsync(request, MaxResponseBytes, ct).ConfigureAwait(false);
        if (response.IsErr)
        {
            return Result<DocumentBody, string>.Err(response.Error.Message);
        }

        var headers = response.Value.Headers;
        return Result<DocumentBody, string>.Ok(new DocumentBody(
            response.Value.Body, headers.GetFirst("Content-Type") ?? "text/html", headers.GetAll("X-Frame-Options"), response.Value.Url,
            CspList.PoliciesOf(headers)));
    }

    /// <summary>Reads the regular file at <paramref name="url"/> for a document at
    /// <paramref name="documentUrl"/>. Refuses a page that is not a file.</summary>
    /// <param name="url">A <c>file:</c> URL.</param>
    /// <param name="documentUrl">The URL of the document that reads the file.</param>
    /// <param name="maxBytes">The largest file to read.</param>
    /// <param name="ct">Cancels the read, which then throws <see cref="OperationCanceledException"/>.</param>
    public static Task<Result<byte[], string>> ReadFileAsync(StarlingUrl url, StarlingUrl documentUrl, int maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(documentUrl);
        return url.IsFile && MayRead(documentUrl, url)
            ? ReadRegularFileAsync(url.ToFileSystemPath(), maxBytes, ct)
            : Task.FromResult(Result<byte[], string>.Err("A page that is not a local file cannot read local files."));
    }

    /// <summary>Reads the regular file at <paramref name="path"/>, following links.
    /// Refuses a directory, device, pipe or socket without reading from it, and a
    /// file longer than <paramref name="maxBytes"/>. The caller has already
    /// decided that the reader may read local files.</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="maxBytes">The largest file to read.</param>
    /// <param name="ct">Cancels the read, which then throws <see cref="OperationCanceledException"/>.</param>
    public static async Task<Result<byte[], string>> ReadRegularFileAsync(string path, int maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            var info = new FileInfo(path);
            // A link reports the length of its own target path, so check the file it leads to.
            if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target)
            {
                info = target;
            }

            if (!info.Exists)
            {
                return Result<byte[], string>.Err($"{info.FullName} is not a regular file.");
            }

            if (info.Length > maxBytes)
            {
                return Result<byte[], string>.Err($"{info.FullName} is larger than {maxBytes} bytes.");
            }

            // Pipes, devices and sockets report no length, and opening a pipe to read
            // waits for a writer. Opening for read and write never waits, so an empty
            // entry opens that way and its handle shows what it is before any read.
            var access = info.Length == 0 ? FileAccess.ReadWrite : FileAccess.Read;
            using var handle = File.OpenHandle(info.FullName, FileMode.Open, access, FileShare.Read, FileOptions.Asynchronous);
            if (handle.Type != FileHandleType.RegularFile)
            {
                return Result<byte[], string>.Err($"{info.FullName} is not a regular file.");
            }

            var length = RandomAccess.GetLength(handle);
            if (length > maxBytes)
            {
                return Result<byte[], string>.Err($"{info.FullName} is larger than {maxBytes} bytes.");
            }

            var bytes = new byte[length];
            var filled = 0;
            int read;
            while (filled < bytes.Length
                && (read = await RandomAccess.ReadAsync(handle, bytes.AsMemory(filled), filled, ct).ConfigureAwait(false)) > 0)
            {
                filled += read;
            }

            return Result<byte[], string>.Ok(filled == bytes.Length ? bytes : bytes[..filled]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<byte[], string>.Err(ex.Message);
        }
    }

    private static NetworkRequest Request(
        StarlingUrl url, FetchClient client, string accept, RequestMode mode, RequestCredentials credentials, RequestMetadata metadata)
    {
        var headers = new HttpHeaders();
        headers.Set("Accept", accept);
        return new NetworkRequest
        {
            Method = "GET",
            Url = url,
            BlobUrlEntry = null,
            Headers = headers,
            Body = null,
            Origin = client.Origin,
            Referrer = client.Url is { IsHttp: true } or { IsHttps: true } ? client.Url : null,
            ReferrerPolicy = ReferrerPolicy.Unset,
            Mode = mode,
            Credentials = credentials,
            Redirect = RequestRedirect.Follow,
            Cache = RequestCache.Default,
            Integrity = "",
            UnsafeRequest = false,
            Metadata = metadata,
            Csp = client.Csp,
        };
    }

    private static string TypeFromExtension(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xml" => "application/xml",
        ".xhtml" or ".xht" => "application/xhtml+xml",
        _ => "text/html",
    };
}
