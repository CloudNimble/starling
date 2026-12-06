// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Starling.Common;
using Starling.Common.Image;
using Starling.Css.Properties;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Engine.Accessibility;
using Starling.Html;
using Starling.Js.Hosting;
using Starling.Js.Parse;
using Starling.Net;
using Starling.Net.Http.Cookies;
using Starling.Paint;

namespace Starling.Engine;

/// <summary>Owns one live page. Operations are serialized and need no UI dispatcher.</summary>
/// <remarks>
/// Navigation commits after load settles. Failed or cancelled loads keep the old page.
/// Call AdvanceAsync to drive timers and animation frames. No background frame loop runs.
/// Returned state, query results, logs and pixels are snapshots owned by the caller.
/// </remarks>
public sealed partial class PageSession : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PageSessionDiagnostics _diagnostics;
    private readonly StarlingEngine _engine;
    private readonly Painter _painter;
    private readonly StarlingHttpClient _http;
    private readonly Starling.Net.Fetch.KeepaliveFetches _keepalive;
    private SessionHistory _history = new();
    private readonly Stopwatch _clock = new();
    private RenderOptions _options;
    private LaidOutPage? _page;
    private DocumentNavigationRequest? _scriptNavigation;
    // The load whose document may ask for a navigation: the one loading, and the one shown once it commits.
    private object? _loadingDocument;
    private object? _activeDocument;
    private bool _disposed;
    private readonly PageInput _input;
    private long _frameTimeMs;
    // What the current call's last navigation did with its response; null until a call loads one.
    private NavigationResult? _lastNavigation;

    /// <summary>Creates a session with no page loaded.</summary>
    /// <param name="options">The viewport and render settings, or null for an 800 by 600 viewport.</param>
    /// <param name="loggerFactory">Receives engine and page console logs.</param>
    /// <param name="scriptCache">See the parameter of the same name on <see cref="StarlingEngine(ILoggerFactory?, Painter?, Func{StarlingHttpClient}?, ParsedSourceCache?)"/>.
    /// Reloads and later pages of one session reuse its cache.</param>
    public PageSession(RenderOptions? options = null, ILoggerFactory? loggerFactory = null, ParsedSourceCache? scriptCache = null)
    {
        _options = options ?? new RenderOptions(new ViewportSize(800, 600), 16);
        ValidateFrame(_options.Viewport, _options.DeviceScaleFactor);
        _diagnostics = new PageSessionDiagnostics(loggerFactory);
        var cookies = new CookieJar();
        var blobUrls = new BlobUrlStore();
        StarlingHttpClient NewClient() => new(new StarlingHttpClientOptions
        {
            CookieJar = cookies,
            BlobUrls = blobUrls,
            LoggerFactory = _diagnostics,
            Languages = _options.Languages,
        });
        _http = NewClient();
        _keepalive = new Starling.Net.Fetch.KeepaliveFetches(_http);
        _options = _options with { Keepalive = _keepalive };
        _painter = new Painter(loggerFactory: _diagnostics);
        _engine = new StarlingEngine(_diagnostics, _painter, NewClient, scriptCache);
        _input = new PageInput(RequirePage, (x, y) => Target(Hit(x, y).Box), () =>
        {
            RelayoutIfNeeded();
            return RequirePage();
        }, SetHoverTarget, ControlScrollX);
    }

    /// <summary>The page-started navigations to other documents that one session call follows. A page that keeps
    /// navigating, such as one that reloads itself from an inline script, stops here.</summary>
    public const int MaxPageNavigationsPerCall = 20;

    public Task<Result<PageState, RenderError>> NavigateAsync(string url, CancellationToken ct = default)
        => NavigatingAsync(() => NavigateToAsync(url, ct), ct);

    public Task<Result<PageState, RenderError>> BackAsync(CancellationToken ct = default)
        => NavigatingAsync(() => TraverseAsync(-1, ct), ct);

    public Task<Result<PageState, RenderError>> ForwardAsync(CancellationToken ct = default)
        => NavigatingAsync(() => TraverseAsync(1, ct), ct);

    public Task<Result<PageState, RenderError>> ReloadAsync(CancellationToken ct = default)
        => NavigatingAsync(() => LoadAsync(_history.Fork(), DocumentContent.Fetched.Instance, userActivation: true, ct), ct);

    public Task<PageState> GetStateAsync(CancellationToken ct = default)
        => ReadAsync(State, ct);

    /// <summary>Shows or hides the page, as a browser does when its tab is shown or hidden. The page's
    /// <c>document.visibilityState</c> follows, and a change fires <c>visibilitychange</c>. A document loaded
    /// while the page is hidden starts hidden. Before the first navigation it sets the state the first page
    /// loads with.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="visibility"/> is not a defined state.</exception>
    public Task<PageState> SetVisibilityAsync(PageVisibility visibility, CancellationToken ct = default)
    {
        var state = visibility switch
        {
            PageVisibility.Visible => DocumentVisibilityState.Visible,
            PageVisibility.Hidden => DocumentVisibilityState.Hidden,
            _ => throw new ArgumentOutOfRangeException(nameof(visibility)),
        };
        return StateAsync(() =>
        {
            _options = _options with { Visibility = state };
            if (_page?.Scripting is { } scripting)
            {
                scripting.UpdateVisibility(state);
                RelayoutIfNeeded();
            }

            return State();
        }, ct);
    }

    /// <summary>Tells the page whether the host's view holds system focus, as a browser window gains or loses
    /// it. <c>document.hasFocus()</c> follows, a change fires <c>focus</c> or <c>blur</c> at the window and the
    /// focused element, and an unfocused page paints its selection in inactive colours without a caret. Pages
    /// start focused. Before the first navigation it sets the state the first page loads with.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="focus"/> is not a defined state.</exception>
    public Task<PageState> SetFocusAsync(PageFocus focus, CancellationToken ct = default)
    {
        var focused = focus switch
        {
            PageFocus.Focused => true,
            PageFocus.Unfocused => false,
            _ => throw new ArgumentOutOfRangeException(nameof(focus)),
        };
        return StateAsync(() =>
        {
            _options = _options with { Unfocused = !focused };
            if (_page is { } page)
            {
                HtmlFocus.SetSystemFocus(page.Document, focused, _input.Dispatch);
                RelayoutIfNeeded();
            }

            return State();
        }, ct);
    }

    /// <summary>
    /// Sets the viewport in CSS pixels and lays out the loaded page again. Before the first navigation it sets
    /// the viewport the first page loads with.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A side is not positive, or the frame would be too large.</exception>
    public Task<PageState> ResizeAsync(ViewportSize viewport, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidateFrame(viewport, _options.DeviceScaleFactor);
            _options = _options with { Viewport = viewport };
            if (_page is null)
            {
                return State();
            }
            Relayout();
            RequirePage().Scripting?.Resize(viewport.Width, viewport.Height);
            Relayout();
            ImageEnvironmentChanged();
            return State();
        }, ct);

    public Task<PageState> AdvanceAsync(long? elapsedMs = null, CancellationToken ct = default)
        => StateAsync(() =>
        {
            var time = elapsedMs ?? Math.Max(_frameTimeMs, _clock.ElapsedMilliseconds);
            if (time < _frameTimeMs)
            {
                throw new ArgumentOutOfRangeException(nameof(elapsedMs), "The frame clock cannot move backwards.");
            }
            _frameTimeMs = time;
            var page = RequirePage();
            page.Scripting?.PumpFrame(_frameTimeMs);
            var scrollState = page.ScrollState;
            page.Scripting?.UpdateIntersectionObservations(page.Viewport.Height);
            // Animation and transition listeners run here and may change the page, so tick before comparing.
            _engine.PrepareAnimationFrame(page, _frameTimeMs, advanceClock: page.Scripting is null);
            RelayoutIfNeeded();
            FixUpFocus();
            RelayoutIfNeeded();

            // Hit-test after any reflow from a scroll callback: it can move the box under the pointer.
            if (_lastPointerHit is { } hit && hit.ScrollVersion != scrollState.OffsetVersion
                && UpdateHoverTarget(hit.X, hit.Y))
            {
                RelayoutIfNeeded();
            }
            return State();
        }, ct);

    public Task<RenderedBitmap> RenderAsync(CancellationToken ct = default)
        => ReadAsync(PaintFrame, ct);

    public Task<IReadOnlyList<PageElement>> QueryAsync(string selector, CancellationToken ct = default)
        => ReadAsync<IReadOnlyList<PageElement>>(() => Query(selector).Select(el => new PageElement(
            el.LocalName, el.Id, el.TextContent, HtmlSerializer.SerializeNode(el),
            HtmlFormControls.IsFormControl(el) ? HtmlFormControls.Value(el) : null)).ToArray(), ct);

    public Task<string> GetComputedStyleAsync(string selector, PropertyId property, CancellationToken ct = default)
        => ReadAsync(() => Starling.Css.Cascade.ComputedStyle.ToCssText(
            RequirePage().Style.Compute(First(selector)).Get(property)), ct);

    public Task<AccessibilityNode> GetAccessibilityTreeAsync(CancellationToken ct = default)
        => ReadAsync(() => AccessibilityTreeBuilder.Build(RequirePage().Root, RequirePage().Document), ct);

    public Task<IReadOnlyList<PageConsoleEntry>> GetConsoleAsync(CancellationToken ct = default)
        => ReadAsync(_diagnostics.ConsoleSnapshot, ct);

    public Task<IReadOnlyList<PageNetworkEntry>> GetNetworkAsync(CancellationToken ct = default)
        => ReadAsync(_diagnostics.NetworkSnapshot, ct);

    /// <summary>
    /// Completes when every image, CSS image and <c>&lt;link&gt;</c> fetch the
    /// page has started so far has finished, and the inserted scripts being
    /// fetched have arrived. The next <see cref="AdvanceAsync"/> runs those
    /// scripts and the image and link events. A deferred lazy image is not in flight until it nears the viewport.
    /// </summary>
    public async Task WaitForResourceFetchesAsync(CancellationToken ct = default)
    {
        var fetches = await ReadAsync(() => Task.WhenAll(_page?.Scripting?.WhenFetchesSettle() ?? Task.CompletedTask, _keepalive.WhenIdle()), ct)
            .ConfigureAwait(false);
        await fetches.WaitAsync(ct).ConfigureAwait(false);
    }

    private Task<Result<PageState, RenderError>> TraverseAsync(int delta, CancellationToken ct)
    {
        if (delta < 0 ? !_history.CanGoBack : !_history.CanGoForward)
        {
            return Task.FromResult(Result<PageState, RenderError>.Err(new RenderError("No history entry in that direction.")));
        }
        if (RequirePage().Scripting?.TryTraverseHistory(delta) ?? _history.TryTraverseSameDocument(delta))
        {
            Relayout();
            return Task.FromResult(Result<PageState, RenderError>.Ok(State()));
        }
        var pending = _history.Fork();
        pending.Go(delta);
        return LoadAsync(pending, DocumentContent.Fetched.Instance, userActivation: true, ct);
    }

    private Task<Result<PageState, RenderError>> NavigateToAsync(string url, CancellationToken ct)
    {
        // HTML "navigate": a URL that differs from the current one only by a non-null fragment stays in the live
        // document, even from browser UI, and fires navigate there.
        if (_page?.Scripting is { } scripting && scripting.TryNavigateToFragment(url))
        {
            Relayout();
            return Task.FromResult(Result<PageState, RenderError>.Ok(State()));
        }

        // HTML "navigate to a javascript: URL": the script runs in the current document's next task, never fetched.
        if (url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(_page?.Scripting is { } current && current.TryNavigateToJavaScriptUrl(url)
                ? Result<PageState, RenderError>.Ok(State())
                : Result<PageState, RenderError>.Err(new RenderError("A javascript: URL needs a page that runs script.")));
        }

        var pending = _history.Fork();
        pending.Navigate(url, new DocumentRequest.Host());
        return LoadAsync(pending, DocumentContent.Fetched.Instance, userActivation: true, ct);
    }

    /// <summary>When true, the session loads no navigation to another document that the page starts, including link
    /// clicks and form submissions. The page sees each one fail. Host navigation, back, forward and reload still
    /// load.</summary>
    public bool RefusePageNavigations { get; init; }

    // Load a navigation the page asked for. The page has fired navigate already.
    private Task<Result<PageState, RenderError>> FollowPageNavigationAsync(DocumentNavigationRequest request, CancellationToken ct)
    {
        if (RefusedNavigation(request) is { } refusal)
        {
            // HTML "navigate": a navigation that yields no document aborts the page's ongoing navigation.
            _page?.Scripting?.NavigationFailed();
            return Task.FromResult(Result<PageState, RenderError>.Err(new RenderError(refusal)));
        }

        switch (request)
        {
            case DocumentNavigationRequest.Load load:
                var pending = _history.Fork();
                var initiator = load.Initiator;
                var documentRequest = new DocumentRequest.Page(initiator.Origin, initiator.Referrer, initiator.ReferrerPolicy)
                {
                    Post = load.Post is { } body ? new PostResource(body.Body, body.ContentType) : null,
                    Creator = initiator.Creator,
                    Blob = load.Blob,
                };
                _ = load.Replace ? pending.Replace(load.Url, documentRequest) : pending.Navigate(load.Url, documentRequest);
                return LoadAsync(pending, DocumentContent.Fetched.Instance, initiator.UserActivation, ct);
            case DocumentNavigationRequest.Reload reload:
                return LoadAsync(_history.Fork(), DocumentContent.Fetched.Instance, reload.UserActivation, ct);
            case DocumentNavigationRequest.Traverse traverse:
                var target = _history.Fork();
                target.Go(traverse.Delta);
                return LoadAsync(target, DocumentContent.Fetched.Instance, traverse.UserActivation, ct);
            case DocumentNavigationRequest.JavaScriptResult result:
                // HTML "evaluate a javascript: URL": the result replaces the entry, which keeps its request.
                var replaced = _history.Fork();
                replaced.Replace(replaced.Reload(), replaced.CurrentEntry.Request);
                return LoadAsync(replaced, new DocumentContent.JavaScriptResult(result.Html, result.Creator), userActivation: false, ct);
            default:
                throw new InvalidOperationException($"Unknown navigation request {request}.");
        }
    }

    private string? RefusedNavigation(DocumentNavigationRequest request)
    {
        if (RefusePageNavigations)
        {
            return "The host refuses navigations that the page starts.";
        }

        return request switch
        {
            DocumentNavigationRequest.Load load => RefusedUrl(load.Url),
            DocumentNavigationRequest.Traverse traverse when _history.EntryAt(traverse.Delta) is null
                => "No history entry in that direction.",
            _ => null,
        };
    }

    // A page may load only the document schemes the engine fetches, and only a file: page may load a file: URL.
    // Like browsers, the session does not let a page put a data: URL in the top-level document, where it could
    // pose as another site.
    private string? RefusedUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target))
        {
            return $"The page navigated to '{url}', which is not an absolute URL.";
        }

        var fromFile = Uri.TryCreate(_history.Current, UriKind.Absolute, out var current) && current.IsFile;
        return target.Scheme switch
        {
            "http" or "https" or "about" or "blob" => null,
            "file" when fromFile => null,
            _ => $"The page navigated to a {target.Scheme}: URL, which the session does not load from this page.",
        };
    }

    // HTML "create navigation params by fetching" with the pending entry's document state: a new entry, a reload
    // and a traversal all send the request the entry keeps. userActivation is true when the user started the load.
    private async Task<Result<PageState, RenderError>> LoadAsync(Js.Hosting.SessionHistory pending, DocumentContent content,
        bool userActivation, CancellationToken ct)
    {
        var url = pending.Reload();
        var request = pending.CurrentEntry.Request;
        LaidOutPage? firstPaint = null;
        LaidOutPage? loaded = null;
        var outgoing = _page;
        var outgoingDocument = _activeDocument;
        var outgoingUnloaded = false;
        var document = new object();
        using var navigation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // HTML "checking if unloading is canceled": beforeunload fires first. There is no prompt to stay.
        // From then on the outgoing page cannot start another navigation.
        _activeDocument = null;
        outgoing?.Scripting?.FireBeforeUnload();
        _loadingDocument = document;
        try
        {
            // The new document opens once its response arrives. The outgoing page unloads then, before any
            // script of the new document runs.
            var options = _options with
            {
                HistoryForDocument = _ =>
                {
                    outgoingUnloaded = true;
                    outgoing?.Scripting?.Dispose();
                    return pending;
                },
                NavigationRequested = request =>
                {
                    if (ReferenceEquals(document, _loadingDocument) || ReferenceEquals(document, _activeDocument))
                    {
                        _scriptNavigation = request;
                    }
                },
            };
            // Supplying a callback keeps the script realm alive. Do not publish
            // this intermediate page while the engine still mutates it.
            var result = await _engine.NavigateDocumentAsync(url, request, content, userActivation, options, _http, page => firstPaint = page, navigation.Token)
                .ConfigureAwait(false);
            if (result.IsErr)
            {
                return Result<PageState, RenderError>.Err(result.Error);
            }

            switch (result.Value)
            {
                case DocumentLoad.NoContent noContent:
                    _lastNavigation = new NavigationResult.NoContent(noContent.Status);
                    return Result<PageState, RenderError>.Ok(State());
                case DocumentLoad.Download download:
                    _lastNavigation = new NavigationResult.Download(download.Response);
                    return Result<PageState, RenderError>.Ok(State());
            }

            loaded = ((DocumentLoad.Page)result.Value).Laid;
            ct.ThrowIfCancellationRequested();
            var old = _page;
            _page = loaded;
            loaded = null;
            _history = pending;
            _activeDocument = document;
            outgoingDocument = null;
            _clock.Restart();
            _frameTimeMs = 0;
            _hoverStyleTarget = null;
            _lastPointerHit = null;
            _input.Reset();
            _engine.PrepareAnimationFrame(_page, 0, advanceClock: _page.Scripting is null);
            AdoptScriptLayout();
            old?.Dispose();
            _lastNavigation = new NavigationResult.Displayed();
            return Result<PageState, RenderError>.Ok(State());
        }
        catch (IOException ex)
        {
            return Result<PageState, RenderError>.Err(new RenderError(ex.Message));
        }
        finally
        {
            _loadingDocument = null;
            if (outgoingDocument is not null && !outgoingUnloaded)
            {
                // The load failed before a response arrived, so the outgoing page stays live. HTML "navigate": a
                // navigation that yields no document aborts the page's ongoing navigation.
                _activeDocument = outgoingDocument;
                outgoing?.Scripting?.NavigationFailed();
            }

            if (!ReferenceEquals(firstPaint, _page))
            {
                firstPaint?.Dispose();
            }
            if (!ReferenceEquals(loaded, firstPaint))
            {
                loaded?.Dispose();
            }
        }
    }

    private PageState State()
    {
        var scroll = _page?.ScrollState.Root;
        return new PageState(_history.Current, _page?.Document.DescendantElements().FirstOrDefault(e => e.LocalName == "title")?.TextContent,
            _options.Viewport, scroll?.OffsetX ?? 0, scroll?.OffsetY ?? 0,
            _history.Entries.ToArray(), _history.Index, _history.CanGoBack, _history.CanGoForward)
        {
            HttpStatus = _page?.HttpStatus,
            Navigation = _lastNavigation,
        };
    }

    private LaidOutPage RequirePage() => _page ?? throw new NoPageLoadedException();

    private void RelayoutIfNeeded()
    {
        var page = RequirePage();
        var current = CurrentLayoutInputs(page);
        if (current == _styledInputs)
        {
            return;
        }

        if (_styledInputs is { } previous && current.AnimationTimeMs is null
            && current == (previous with { Hovered = current.Hovered })
            && TryRepaintHover(page, previous.Hovered) && TryRepaintHover(page, current.Hovered))
        {
            _styledInputs = current;
            return;
        }
        Relayout();
    }

    private void ImageEnvironmentChanged()
    {
        var page = RequirePage();
        page.Scripting?.EnvironmentChanged(new ImageSourceContext(
            _options.Viewport.Width, _options.FontSize, _options.DeviceScaleFactor, page.Style.MediaContext));
    }

    private void Relayout()
    {
        var old = RequirePage();
        old.Style.MediaContext = _options.MediaFor(old.Style.MediaContext);
        old.Style.InteractionContext = new SelectorMatchContext
        {
            HoveredElement = old.Style.InteractionContext?.HoveredElement,
        };
        _engine.PrepareAnimationFrame(old, _frameTimeMs, advanceClock: old.Scripting is null);
        var viewport = new Starling.Layout.Size(_options.Viewport.Width, _options.Viewport.Height);
        var root = _engine.LayoutWithPageStyle(old, viewport, _frameTimeMs);
        _page = old.Relayout(root, old.Style, viewport);
        AdoptScriptLayout();
        old.Dispose();
        // A DOM or stylesheet edit can change which hovered ancestor a rule reads.
        _hoverStyleTarget = _page.Style.HoverStyleTarget(_page.Style.InteractionContext?.HoveredElement);
        _styledInputs = CurrentLayoutInputs(_page);
    }

    private void AdoptScriptLayout()
    {
        var page = RequirePage();
        _hoverPaintStyles.Clear();
        // Capture this document, not the session's next page: unload handlers
        // may still read geometry after navigation replaces the current page.
        _engine.AdoptScriptLayout(page, () => _frameTimeMs);
    }

    private IEnumerable<Element> Query(string selector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        var list = SelectorParser.ParseSelectorList(selector);
        if (list.Selectors.Count == 0)
        {
            throw new ArgumentException("Invalid selector.", nameof(selector));
        }
        return RequirePage().Document.DescendantElements().Where(el => SelectorMatcher.Matches(list, el));
    }

    private Element First(string selector)
        => Query(selector).FirstOrDefault() ?? throw new InvalidOperationException($"No element matches '{selector}'.");

    /// <summary>The page's frame windows at all depths, and the frames whose documents it paints.</summary>
    internal Task<(int Windows, int Painted)> CountFramesAsync(CancellationToken ct = default)
        => ReadAsync(() => (RequirePage().Scripting?.FrameWindowCount ?? 0, RequirePage().Images.FrameCount), ct);

    private Task<T> ReadAsync<T>(Func<T> work, CancellationToken ct)
        => RunAsync(() => Task.FromResult(work()), ct);

    // A call that can run page script. It then loads the documents the page navigated to.
    private Task<PageState> StateAsync(Func<PageState> work, CancellationToken ct)
        => RunAsync(async () =>
        {
            var state = work();
            return await FollowPageNavigationsAsync(ct).ConfigureAwait(false) ? State() : state;
        }, ct);

    private Task<Result<PageState, RenderError>> NavigatingAsync(Func<Task<Result<PageState, RenderError>>> work, CancellationToken ct)
        => RunAsync(async () =>
        {
            var result = await work().ConfigureAwait(false);
            return await FollowPageNavigationsAsync(ct).ConfigureAwait(false) ? Result<PageState, RenderError>.Ok(State()) : result;
        }, ct);

    // Returns true when the page asked for a navigation, which can change the page even when it fails. A failed or
    // refused navigation keeps the page and logs a console warning.
    private async Task<bool> FollowPageNavigationsAsync(CancellationToken ct)
    {
        var followed = false;
        for (var count = 0; _scriptNavigation is { } request; count++)
        {
            _scriptNavigation = null;
            followed = true;
            if (count == MaxPageNavigationsPerCall)
            {
                _diagnostics.AddConsole(LogLevel.Warning,
                    $"The session stopped following page navigations after {MaxPageNavigationsPerCall} in one call.");
                break;
            }

            var result = await FollowPageNavigationAsync(request, ct).ConfigureAwait(false);
            if (result.IsErr)
            {
                _diagnostics.AddConsole(LogLevel.Warning, $"Page navigation not loaded: {result.Error.Message}");
            }
        }

        return followed;
    }

    private async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var previous = PageSessionDiagnostics.Current.Value;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            PageSessionDiagnostics.Current.Value = _diagnostics;
            _lastNavigation = null;
            return await work().ConfigureAwait(false);
        }
        finally
        {
            PageSessionDiagnostics.Current.Value = previous;
            _gate.Release();
        }
    }

    private static void ValidateViewport(ViewportSize viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewport));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                _page?.Dispose();
                // Beacons and keepalive fetches outlive the page, as they outlive a closed browser tab.
                await _keepalive.WhenIdle().ConfigureAwait(false);
            }
            finally
            {
                _page = null;
                _http.Dispose();
                _diagnostics.Dispose();
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}

public sealed record PageState(string? Url, string? Title, ViewportSize Viewport, double ScrollX, double ScrollY,
    IReadOnlyList<string> History, int HistoryIndex, bool CanGoBack, bool CanGoForward)
{
    /// <summary>The HTTP status of the shown document's response, or null when no document is shown or it did
    /// not come over HTTP. A document with an error status, such as 404, shows its body.</summary>
    public required int? HttpStatus { get; init; }

    /// <summary>What the last navigation this call loaded did with its response, or null when the call loaded
    /// no response.</summary>
    public required NavigationResult? Navigation { get; init; }
}

public sealed record PageElement(string TagName, string Id, string Text, string Html, string? Value);

/// <summary>Whether the host shows the page, which <c>document.visibilityState</c> reports.</summary>
public enum PageVisibility
{
    Unset = 0,
    Visible,
    Hidden,
}

/// <summary>Whether the host's view holds system focus.</summary>
public enum PageFocus
{
    Unset = 0,
    Focused = 1,
    Unfocused = 2,
}
