// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using System.Text;
using Starling.Common;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Net;
using Starling.Net.Fetch;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Bindings;

public static partial class IFrameBinding
{
    // A fetch that blocks the page's event loop ends after this long, whatever
    // the server does.
    private static readonly TimeSpan BlockingFetchLimit = TimeSpan.FromSeconds(10);

    private static readonly ConditionalWeakTable<Element, CancellationTokenSource> FrameFetches = new();
    private static readonly Lock FrameFetchLock = new();

    // Starts the frame's document fetch, which the page's end also aborts. A
    // fetch still in flight for the frame is aborted.
    private static CancellationTokenSource BeginFrameFetch(Element frame, CancellationToken page)
    {
        var fetch = CancellationTokenSource.CreateLinkedTokenSource(page);
        lock (FrameFetchLock)
        {
            if (FrameFetches.TryGetValue(frame, out var previous))
            {
                previous.Cancel();
            }

            FrameFetches.AddOrUpdate(frame, fetch);
        }

        return fetch;
    }

    private static void AbortFrameFetch(Element frame)
    {
        lock (FrameFetchLock)
        {
            if (FrameFetches.TryGetValue(frame, out var fetch))
            {
                FrameFetches.Remove(frame);
                fetch.Cancel();
            }
        }
    }

    // Only the fetch's own completion disposes it, after the table lets go of
    // it, so a cancel never meets a disposed source.
    private static void EndFrameFetch(Element frame, CancellationTokenSource fetch)
    {
        lock (FrameFetchLock)
        {
            if (FrameFetches.TryGetValue(frame, out var current) && ReferenceEquals(current, fetch))
            {
                FrameFetches.Remove(frame);
            }
        }

        fetch.Dispose();
    }

    private static Task<Result<DocumentBody, string>> FetchFrameDocumentAsync(
        JsRealm parentRealm, ParentEnv parent, string url, CancellationToken ct) =>
        ParseUrl(url) is { } target && ParseUrl(parent.DocumentUrl) is { } documentUrl
            ? GuardedFetch.FetchDocumentAsync(parent.Http, target, new FetchClient(documentUrl, WindowProxies.OriginOf(parentRealm)), ct)
            : Task.FromResult(Result<DocumentBody, string>.Err($"'{url}' is not a URL."));

    // A classic script of a frame document, fetched for the frame's own origin.
    private static string FetchFrameScript(BrowsingContext ctx, ParentEnv parent, string frameUrl, string url, CancellationToken ct)
    {
        if (ParseUrl(url) is not { } target || ParseUrl(frameUrl) is not { } documentUrl || ctx.Runtime is not { } runtime)
        {
            throw new IOException($"'{url}' is not a URL.");
        }

        var client = new FetchClient(documentUrl, WindowProxies.OriginOf(runtime.Realm));
        var fetched = WaitBounded(
            token => GuardedFetch.FetchSubresourceAsync(
                () => parent.Http ?? throw new InvalidOperationException("The page has no HTTP client."),
                target, client, CorsSettings.NoCors, "*/*", token),
            ct);
        return fetched.IsOk ? Encoding.UTF8.GetString(fetched.Value.Bytes) : throw new IOException(fetched.Error);
    }

    // Waits on the event loop for a fetch that the frame, the page or the limit ends.
    private static T WaitBounded<T>(Func<CancellationToken, Task<T>> fetch, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(BlockingFetchLimit);
        return fetch(limit.Token).GetAwaiter().GetResult();
    }

    private static StarlingUrl? ParseUrl(string url) => Url.UrlParser.Parse(url) is { IsOk: true } parsed ? parsed.Value : null;

    // The one rule of GuardedFetch. A URL that does not parse is not a file.
    private static bool MayRead(string documentUrl, string url) =>
        ParseUrl(url) is not { IsFile: true } target || (ParseUrl(documentUrl) is { } document && GuardedFetch.MayRead(document, target));
}
