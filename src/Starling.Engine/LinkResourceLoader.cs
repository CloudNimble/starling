// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Hosting;
using Starling.Net;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

/// <summary>
/// HTML §4.2.4 "fetch and process the linked resource" for the
/// <c>&lt;link&gt;</c> types that fire <c>load</c> and <c>error</c> while a page
/// runs script: "stylesheet", "preload" (§4.6.7.15) and "modulepreload" (§4.6.8). A link
/// is processed when it becomes connected or its <c>href</c>, <c>rel</c> or
/// <c>disabled</c> changes. Parser links get their event the
/// same way; their fetch is often already cached.
/// </summary>
/// <remarks>
/// The DOM hooks only queue requests. The engine's pump completes them, so
/// sheets, modules and events change the document on the thread that runs
/// script. A link with both types is processed as a stylesheet.
/// </remarks>
internal sealed class LinkResourceLoader
{
    /// <summary>One fetch for one link. <see cref="Complete"/> runs on the
    /// script thread after <see cref="Fetch"/> finishes and returns true for
    /// <c>load</c>, false for <c>error</c>.</summary>
    private sealed record Request(Element Link, Task Fetch, Func<bool> Complete);

    // Fetch destinations the `as` attribute maps to a state. A value outside
    // this set maps to no state, which modulepreload treats as "script".
    private static readonly HashSet<string> Destinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "audio", "audioworklet", "document", "embed", "fetch", "font", "frame", "iframe", "image", "json",
        "manifest", "object", "paintworklet", "report", "script", "serviceworker", "sharedworker", "style",
        "text", "track", "video", "webidentity", "worker", "xslt",
    };

    // The script-like module preload destinations. "json", "style" and "text"
    // are module preload destinations too, but the module map holds only
    // JavaScript modules, so those links fire error.
    private static readonly HashSet<string> ScriptLikeDestinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "audioworklet", "paintworklet", "serviceworker", "sharedworker", "worker",
    };

    private const int MaxPreloadBytes = 64 * 1024 * 1024;

    private readonly StylesheetFetcher _stylesheets;
    private readonly ScriptFetcher _scripts;
    private readonly StarlingHttpClient _http;
    private readonly StarlingUrl _baseUrl;
    private readonly IScriptSession _session;
    // Ends with the navigation or with the page, whichever comes first.
    private readonly CancellationTokenSource _lifetime;
    private readonly CancellationToken _ct;
    // Guarded by _pending: the live pump and an off-thread script continuation
    // can both reach the DOM hooks.
    private readonly List<Request> _pending = [];
    // The current request of each link. A request it replaced completes
    // without an effect or an event (HTML §4.6.8 "process the linked resource" step 2).
    private readonly Dictionary<Element, Request> _current = new(ReferenceEqualityComparer.Instance);

    public LinkResourceLoader(
        StylesheetFetcher stylesheets, ScriptFetcher scripts, StarlingHttpClient http, StarlingUrl baseUrl, IScriptSession session,
        CancellationToken ct)
    {
        _stylesheets = stylesheets;
        _scripts = scripts;
        _http = http;
        _baseUrl = baseUrl;
        _session = session;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ct = _lifetime.Token;
    }

    /// <summary>Queues the links the parser inserted, so they fire their events.</summary>
    public void QueueParserLinks(Document document)
    {
        foreach (var link in document.GetElementsByTagName("link"))
        {
            Process(link);
        }
    }

    public void OnConnected(Node node)
    {
        if (node is Element { LocalName: "link" } link)
        {
            Process(link);
        }
    }

    public void OnAttributeChanged(Element element, string name)
    {
        if (element.LocalName == "link" && element.IsConnected && name is "href" or "rel" or "disabled")
        {
            Process(element);
        }
    }

    /// <summary>Waits for every queued fetch, then completes them in request
    /// order. Returns false when nothing was queued.</summary>
    public async Task<bool> DrainAsync()
    {
        Request[] batch;
        lock (_pending)
        {
            if (_pending.Count == 0)
            {
                return false;
            }

            batch = [.. _pending];
            _pending.Clear();
        }

        foreach (var request in batch)
        {
            await request.Fetch.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _ct.ThrowIfCancellationRequested();
            Complete(request);
        }

        return true;
    }

    /// <summary>Aborts the fetches in flight. The page that owned them is gone.</summary>
    public void Stop()
    {
        _lifetime.Cancel();
        lock (_pending)
        {
            _pending.Clear();
            _current.Clear();
        }
    }

    /// <summary>Completes when the fetches queued now have finished, whatever their outcome.</summary>
    public Task WhenFetchesSettle()
    {
        Task[] fetches;
        lock (_pending)
        {
            fetches = [.. _pending.Select(static r => r.Fetch)];
        }

        return fetches.Length == 0 ? Task.CompletedTask : Task.WhenAll(fetches).ContinueWith(
            static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Completes the queued requests whose fetch has finished, without
    /// waiting. Returns true when one completed.</summary>
    public bool CompleteFinished()
    {
        List<Request>? done = null;
        lock (_pending)
        {
            for (var i = 0; i < _pending.Count;)
            {
                if (_pending[i].Fetch.IsCompleted)
                {
                    (done ??= []).Add(_pending[i]);
                    _pending.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }
        }

        if (done is null)
        {
            return false;
        }

        foreach (var request in done)
        {
            Complete(request);
        }

        return true;
    }

    private void Process(Element link)
    {
        lock (_pending)
        {
            _current.Remove(link);
            if (CreateRequest(link) is not { } request)
            {
                return;
            }

            _current[link] = request;
            _pending.Add(request);
        }
    }

    private Request? CreateRequest(Element link)
    {
        if (link.IsConnected && _stylesheets.TryGetSheetUrl(link, _baseUrl) is { } sheetUrl)
        {
            var sheetFetch = _stylesheets.FetchSheetAsync(sheetUrl, _ct);
            return new Request(link, sheetFetch, () =>
            {
                var sheet = sheetFetch.IsCompletedSuccessfully ? sheetFetch.Result : null;
                DocumentStyleSheets.SetLinkSheet(link, sheet, sheetUrl.ToString());
                return sheet is not null;
            });
        }

        DocumentStyleSheets.SetLinkSheet(link, null, null);
        if (link.IsConnected && HasRelToken(link, "preload"))
        {
            return CreatePreload(link);
        }

        if (!link.IsConnected || !HasRelToken(link, "modulepreload") || link.GetAttribute("href") is not { Length: > 0 } href)
        {
            return null;
        }

        // HTML §4.6.8 modulepreload step 3: a destination that is not a module
        // preload destination fires error without a fetch.
        var asValue = link.GetAttribute("as");
        if (asValue is not null && Destinations.Contains(asValue) && !ScriptLikeDestinations.Contains(asValue))
        {
            return new Request(link, Task.CompletedTask, static () => false);
        }

        var parsed = UrlParser.Parse(href, _baseUrl);
        if (parsed.IsErr)
        {
            return null;
        }

        var url = parsed.Value;
        var moduleFetch = _scripts.FetchSourceAsync(url, _ct);
        return new Request(link, moduleFetch, () =>
            moduleFetch.IsCompletedSuccessfully && moduleFetch.Result is not null && _session.PreloadModule(url));
    }

    // HTML §4.6.7.15: a preload with a valid destination fetches its resource.
    // Style sheets and scripts land in the caches their fetchers keep.
    private Request? CreatePreload(Element link)
    {
        var asValue = link.GetAttribute("as");
        if (asValue is null || !Destinations.Contains(asValue)
            || link.GetAttribute("href") is not { Length: > 0 } href || UrlParser.Parse(href, _baseUrl) is not { IsOk: true } parsed)
        {
            return null;
        }

        var url = parsed.Value;
        var fetch = asValue.ToLowerInvariant() switch
        {
            "style" => Succeeded(_stylesheets.FetchSheetAsync(url, _ct)),
            "script" => Succeeded(_scripts.FetchSourceAsync(url, _ct)),
            var destination => FetchPreloadAsync(url, destination, link.GetAttribute("crossorigin")),
        };
        return new Request(link, fetch, () => fetch.IsCompletedSuccessfully && fetch.Result);

        static async Task<bool> Succeeded<T>(Task<T?> fetch) where T : class =>
            await fetch.ConfigureAwait(false) is not null;
    }

    private async Task<bool> FetchPreloadAsync(StarlingUrl url, string destination, string? crossOrigin)
    {
        // HTML §2.5.4 "create a potential-CORS request": fonts and fetches are always CORS.
        var cors = crossOrigin is not null || destination.Equals("font", StringComparison.OrdinalIgnoreCase)
            || destination.Equals("fetch", StringComparison.OrdinalIgnoreCase);
        var request = new NetworkRequest
        {
            Method = "GET",
            Url = url,
            BlobUrlEntry = null,
            Headers = new HttpHeaders(),
            Body = null,
            Origin = UrlComponents.Origin(_baseUrl),
            Referrer = _baseUrl is { IsHttp: true } or { IsHttps: true } ? _baseUrl : null,
            ReferrerPolicy = ReferrerPolicy.Unset,
            Mode = cors ? RequestMode.Cors : RequestMode.NoCors,
            Credentials = "use-credentials".Equals(crossOrigin, StringComparison.OrdinalIgnoreCase) ? RequestCredentials.Include
                : cors ? RequestCredentials.SameOrigin : RequestCredentials.Include,
            Redirect = RequestRedirect.Follow,
            Cache = RequestCache.Default,
            Integrity = "",
            UnsafeRequest = false,
        };
        var response = await _http.FetchSubresourceAsync(request, MaxPreloadBytes, _ct).ConfigureAwait(false);
        return response.IsOk && (response.Value.Type == ResponseType.Opaque || response.Value.Status is >= 200 and < 300);
    }

    private void Complete(Request request)
    {
        lock (_pending)
        {
            if (!_current.TryGetValue(request.Link, out var current) || !ReferenceEquals(current, request))
            {
                return;
            }

            _current.Remove(request.Link);
        }

        _session.DispatchEvent(request.Link, new Event(request.Complete() ? "load" : "error"));
    }

    private static bool HasRelToken(Element link, string token)
    {
        foreach (var part in (link.GetAttribute("rel") ?? "").Split(
            [' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
