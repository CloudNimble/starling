using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Hosting;
using Starling.Net;

namespace Starling.Engine;

/// <summary>
/// The live JavaScript context retained for an interactively-loaded page so the
/// shell can keep driving it <em>after</em> first paint. It lets the shell:
/// <list type="bullet">
/// <item>dispatch DOM events (input/change/focus/keydown/…) into page listeners
/// via <see cref="DispatchEvent"/>, so forms and search-as-you-type handlers
/// run; and</item>
/// <item>pump the page's event loop — microtasks, <c>setTimeout</c>/<c>setInterval</c>,
/// <c>requestAnimationFrame</c>, and <c>fetch</c>/XHR completions — against real
/// wall-clock time via <see cref="PumpFrame"/>.</item>
/// </list>
/// Owned by the <see cref="LaidOutPage"/> and disposed with it (tearing down the
/// JS HTTP client, the script fetcher, and the realm's DOM hooks). On a relayout
/// (resize / form edit) the owning page transfers this object to its successor,
/// so the same live realm survives reflows.
/// </summary>
/// <remarks>
/// The live realm is reached only through the <see cref="IScriptSession"/> seam
/// to the Starling JS engine, which owns the realm, the simulated loop, and the
/// dynamic-script runner; this host just routes the shell's post-load events and
/// pump ticks into it.
/// </remarks>
/// <remarks>
/// Calls must be serialized after loading settles. No UI thread is required.
/// Off-thread <c>fetch</c>/XHR completions enqueue resolve jobs onto
/// the realm's (thread-safe) microtask queue, which <see cref="PumpFrame"/> drains.
/// </remarks>
public sealed class PageScripting : IDisposable
{
    private readonly IScriptSession _session;
    private readonly StarlingHttpClient _http;
    private readonly ScriptFetcher _fetcher;
    private readonly LinkResourceLoader _links;
    private readonly ImageFetcher.LiveImages _images;
    private readonly LiveFontLoads? _fonts;
    private readonly Document _document;
    // The page's shared scroll store. Offset
    // writes only flag it; this host drains the flagged set once per
    // PumpFrame and dispatches the coalesced scroll events. Null for callers
    // that predate the store (bare unit hosts).
    private readonly Starling.Layout.Scroll.ScrollStateStore? _scrollState;
    // Reused per frame so the steady-state no-scroll tick allocates nothing.
    private readonly List<Element> _scrollEventTargets = [];
    private bool _inScrollSteps;
    private bool _beforeUnloadFired;
    private bool _disposed;

    internal PageScripting(
        IScriptSession session, StarlingHttpClient http, ScriptFetcher fetcher, LinkResourceLoader links, ImageFetcher.LiveImages images,
        Document document, Starling.Layout.Scroll.ScrollStateStore? scrollState = null, BoxLayoutHost? layoutHost = null,
        LiveFontLoads? fonts = null)
    {
        _fonts = fonts;
        _session = session;
        _http = http;
        _fetcher = fetcher;
        _links = links;
        _images = images;
        _document = document;
        _scrollState = scrollState;
        LayoutHost = layoutHost;
    }

    internal BoxLayoutHost? LayoutHost { get; }

    internal bool TryTraverseHistory(int delta) => _session.TryTraverseHistory(delta);

    internal bool TryNavigateToFragment(string url) => !_disposed && _session.TryNavigateToFragment(url);

    internal bool TryNavigateToJavaScriptUrl(string url) => !_disposed && _session.TryNavigateToJavaScriptUrl(url);

    // The page stays after its navigation failed: a later navigation fires beforeunload again.
    internal void NavigationFailed()
    {
        if (!_disposed)
        {
            _beforeUnloadFired = false;
            _session.AbortOngoingNavigation();
        }
    }

    /// <summary>The document whose realm this drives — equals the owning page's.</summary>
    public Document Document => _document;

    public void Resize(int width, int height) => _session.Resize(width, height);

    internal void SetDevicePixelRatio(double ratio) => _session.SetDevicePixelRatio(ratio);

    /// <summary>Lets images pick their sources again for a new viewport, scale or media.</summary>
    internal void EnvironmentChanged(ImageSourceContext context)
    {
        if (!_disposed)
        {
            _images.EnvironmentChanged(context);
        }
    }

    /// <summary>
    /// Dispatch <paramref name="evt"/> to <paramref name="target"/> with the
    /// realm's VM active so JS listeners run, then drain the microtasks they
    /// queue. Returns true when the dispatch mutated the DOM (the shell should
    /// re-render). Exceptions thrown by page listeners are swallowed by the
    /// engine's console pipe, never surfacing to the shell.
    /// </summary>
    public bool DispatchEvent(EventTarget target, Event evt)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(evt);
        if (_disposed)
        {
            return false;
        }

        return _session.DispatchEvent(target, evt);
    }

    /// <summary>
    /// Advance the page's event loop to <paramref name="elapsedMs"/> (real ms
    /// elapsed since the shell began driving this host), firing any due timers
    /// and one <c>requestAnimationFrame</c> frame, and draining microtasks plus
    /// any <c>fetch</c>/XHR completions that landed since the last pump. Returns
    /// true when the DOM changed and the shell should re-render.
    /// </summary>
    public bool PumpFrame(long elapsedMs)
    {
        if (_disposed)
        {
            return false;
        }
        // HTML event loop ordering: the scroll steps run before this frame's
        // requestAnimationFrame callbacks (which fire inside the session's
        // pump below). A rAF scheduled by a scroll listener still lands in
        // this same frame's rAF phase, matching the spec.
        var mutated = RunScrollSteps();
        // Image events are tasks; the frame pump then drains their microtasks.
        mutated |= _images.Pump(FireImageEvent, nearViewport: null);
        mutated |= _fonts?.Pump() ?? false;
        mutated |= _session.PumpFrame(elapsedMs);
        mutated |= _links.CompleteFinished();
        return mutated;
    }

    /// <summary>
    /// "Run the scroll steps": drain every
    /// scroll target the store flagged since the last frame and dispatch their
    /// coalesced <c>scroll</c> events through the session. Runs from the frame
    /// pump only — never from the wheel handler, never inside a paint. The
    /// flags are cleared before any listener runs, so a listener that writes
    /// an offset re-flags its target for the NEXT frame's drain instead of
    /// recursing this one (the latch guards hosts that re-enter the pump from
    /// a listener).
    /// </summary>
    private bool RunScrollSteps()
    {
        var store = _scrollState;
        if (store is null || _inScrollSteps || !store.HasPendingEvents)
        {
            return false;
        }

        _inScrollSteps = true;
        try
        {
            store.DrainPendingEventTargets(_scrollEventTargets, out var documentScrolled);
            var mutated = _session.DispatchScrollEvents(_scrollEventTargets, documentScrolled);
            _scrollEventTargets.Clear();
            return mutated;
        }
        finally
        {
            _inScrollSteps = false;
        }
    }

    /// <summary>
    /// Starts lazy image loads near the viewport and runs the
    /// IntersectionObserver "update intersection observations" step of a
    /// rendering update. Returns true when an observer callback mutated the DOM.
    /// </summary>
    public bool UpdateIntersectionObservations(double viewportHeight)
    {
        if (_disposed)
        {
            return false;
        }

        var mutated = false;
        if (_images.HasDeferred && LayoutHost is { } layout)
        {
            // HTML §2.5.7: a lazy image loads once it nears the viewport.
            mutated = _images.Pump(FireImageEvent, image => layout.TryGetBoundingClientRect(image, out var rect)
                && ImageFetcher.LiveImages.IsNear(rect.Top, rect.Bottom, 0, viewportHeight));
        }

        return _session.UpdateIntersectionObservations() | mutated;
    }

    internal int FrameWindowCount => _disposed ? 0 : _session.FrameWindowCount;

    /// <summary>Completes when the image, link and script fetches in flight now have finished.</summary>
    internal Task WhenFetchesSettle() => _disposed ? Task.CompletedTask
        : Task.WhenAll(_images.WhenFetchesSettle(), _links.WhenFetchesSettle(), _session.WhenInsertedScriptsSettle(), _session.WhenFrameFetchesSettle(),
            _fonts?.WhenFetchesSettle() ?? Task.CompletedTask);

    private void FireImageEvent(Element image, string type) => _session.DispatchEvent(image, new Event(type));

    /// <summary>HTML "update the visibility state" for the page and its frames.</summary>
    internal void UpdateVisibility(DocumentVisibilityState state)
    {
        if (!_disposed)
        {
            _session.UpdateVisibility(state);
        }
    }

    /// <summary>Fire <c>beforeunload</c> once, when a navigation to another document begins.</summary>
    internal void FireBeforeUnload()
    {
        if (_disposed || _beforeUnloadFired)
        {
            return;
        }

        _beforeUnloadFired = true;
        _session.FireBeforeUnload();
    }

    /// <summary>Unload the document: <c>beforeunload</c> if it has not fired, then <c>pagehide</c> and
    /// <c>unload</c>. Then the realm stops: no timer, frame, socket or fetch callback of this page runs again.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FireBeforeUnload();
        _disposed = true;
        _session.FireUnload();
        // Make the document inert again and release the JS-owned resources. The
        // session's own Dispose unregisters the realm's src/inject hooks.
        _document.NodeConnected = null;
        _document.ResourceAttributeChanged = null;
        _images.Detach();
        _links.Stop();
        _fonts?.Dispose();
        _session.Dispose();
        _http.Dispose();
        _fetcher.Dispose();
    }
}
