using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common;
using Starling.Common.Diagnostics;
using Starling.Js.Hosting;
using Starling.Js.Parse;
using Starling.Net;
using Starling.Net.Http.Cookies;

namespace Starling.Engine;

/// <summary>
/// Small stateful browsing session for headless and shell hosts. It keeps
/// navigation history and a shared cookie jar across page loads.
/// </summary>
public sealed class BrowserSession : IDisposable
{
    private readonly StarlingEngine _engine;
    private readonly ILoggerFactory _loggerFactory;
    private readonly StarlingHttpClient _http;
    private readonly Lock _commitLock = new();

    /// <summary>Creates a session with its own history.</summary>
    /// <param name="loggerFactory">Receives engine and page console logs.</param>
    /// <param name="cookieJar">The cookies the session sends, or null for a new jar.</param>
    /// <param name="scriptCache">See the parameter of the same name on <see cref="StarlingEngine(ILoggerFactory?, Starling.Paint.Painter?, Func{StarlingHttpClient}?, ParsedSourceCache?)"/>.</param>
    public BrowserSession(ILoggerFactory? loggerFactory = null, CookieJar? cookieJar = null, ParsedSourceCache? scriptCache = null)
    {
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        Cookies = cookieJar ?? new CookieJar();
        var blobUrls = new BlobUrlStore();
        StarlingHttpClient NewClient() => new(new StarlingHttpClientOptions
        {
            CookieJar = Cookies,
            BlobUrls = blobUrls,
            LoggerFactory = _loggerFactory,
        });
        _http = NewClient();
        _engine = new StarlingEngine(_loggerFactory, httpFactory: NewClient, scriptCache: scriptCache);
    }

    public SessionHistory History { get; private set; } = new();
    public CookieJar Cookies { get; }

    private (RenderOptions Options, Action Commit) BeginNavigation(RenderOptions options, DocumentRequest request)
    {
        var pending = new SessionHistory();
        SessionHistory OpenDocument(string url)
        {
            pending.Navigate(url, request);
            pending.RebaseNavigation(History);
            return pending;
        }
        void Commit()
        {
            lock (_commitLock)
            {
                pending.RebaseNavigation(History);
                History = pending;
            }
        }
        return (options with { HistoryForDocument = OpenDocument }, Commit);
    }

    private (string Url, DocumentRequest Request, RenderOptions Options) BeginTraversal(RenderOptions options, Func<SessionHistory, string> move)
    {
        lock (_commitLock)
        {
            var pending = History.Fork();
            var url = move(pending);
            History = pending;
            return (url, pending.CurrentEntry.Request, options with { HistoryForDocument = _ => pending });
        }
    }

    public async Task<Result<RenderOutcome, RenderError>> NavigateAsync(
        string url,
        RenderOptions options,
        string outputPath,
        CancellationToken ct = default)
    {
        return await TrackAsync("navigate", url, async () =>
        {
            var navigation = BeginNavigation(options, new DocumentRequest.Host());
            var result = await _engine.RenderAsync(url, navigation.Options, outputPath, ct).ConfigureAwait(false);
            if (result.IsOk)
            {
                navigation.Commit();
            }

            return result;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Same flow as <see cref="NavigateAsync"/> but returns a laid-out page
    /// the caller can walk for interactive rendering, instead of saving a PNG.
    /// </summary>
    /// <remarks>
    /// History commits at navigation-commit time — first paint on the
    /// progressive (scripted) path, or successful settle on the snapshot
    /// (script-free) path — not after the deferred phase finishes. That way
    /// a navigation the user already saw is recorded in history even if a
    /// later click cancels its deferred phase, matching browser behaviour
    /// and keeping Back/Forward from "skipping" a page the user visited.
    /// </remarks>
    public Task<Result<LaidOutPage, RenderError>> NavigateInteractiveAsync(
        string url,
        RenderOptions options,
        CancellationToken ct = default,
        Action<LaidOutPage>? onFirstPaint = null)
        => NavigateWithHistoryAsync(
            "navigate",
            url,
            new DocumentRequest.Host(),
            options,
            onFirstPaint,
            (navigationOptions, onCommit) => _engine.LayoutPageAsync(url, navigationOptions, ct, sharedHttp: _http, onFirstPaint: onCommit));

    /// <summary>
    /// Navigates by posting a form to <paramref name="url"/>, with the same
    /// history commit as <see cref="NavigateInteractiveAsync"/>. Back, Forward
    /// and Reload to that entry post the same body again. The initiator is the page that submitted the form, from <see cref="LaidOutPage.InitiatorFor"/>.
    /// </summary>
    public Task<Result<LaidOutPage, RenderError>> PostInteractiveAsync(
        string url,
        FormPost post,
        Js.Hosting.NavigationInitiator initiator,
        RenderOptions options,
        Action<LaidOutPage>? onFirstPaint,
        CancellationToken ct)
        => NavigateWithHistoryAsync(
            "post",
            url,
            new DocumentRequest.Page(initiator.Origin, initiator.Referrer, initiator.ReferrerPolicy)
            {
                Post = new PostResource(post.Body, post.ContentType),
                Creator = initiator.Creator,
            },
            options,
            onFirstPaint,
            (navigationOptions, onCommit) => _engine.LayoutPostedPageAsync(url, post, initiator, navigationOptions, _http, onCommit, ct));

    /// <summary>
    /// Follows a link or GET form of the shown page, with the same history commit as
    /// <see cref="NavigateInteractiveAsync"/>. The request sends the initiator's page as its
    /// referrer. Get the initiator from <see cref="LaidOutPage.InitiatorFor"/>.
    /// </summary>
    public Task<Result<LaidOutPage, RenderError>> FollowInteractiveAsync(
        string url,
        Js.Hosting.NavigationInitiator initiator,
        RenderOptions options,
        Action<LaidOutPage>? onFirstPaint,
        CancellationToken ct)
        => NavigateWithHistoryAsync(
            "follow",
            url,
            new DocumentRequest.Page(initiator.Origin, initiator.Referrer, initiator.ReferrerPolicy) { Creator = initiator.Creator },
            options,
            onFirstPaint,
            (navigationOptions, onCommit) => _engine.LayoutFollowedPageAsync(url, initiator, navigationOptions, _http, onCommit, ct));

    private async Task<Result<LaidOutPage, RenderError>> NavigateWithHistoryAsync(
        string operation,
        string url,
        DocumentRequest request,
        RenderOptions options,
        Action<LaidOutPage>? onFirstPaint,
        Func<RenderOptions, Action<LaidOutPage>, Task<Result<LaidOutPage, RenderError>>> layout)
    {
        return await TrackAsync(operation, url, async () =>
        {
            var committed = false;
            var navigation = BeginNavigation(options, request);
            void Commit()
            {
                if (committed)
                {
                    return;
                }

                committed = true;
                navigation.Commit();
            }
            void OnCommit(LaidOutPage page)
            {
                Commit();
                onFirstPaint?.Invoke(page);
            }
            var result = await layout(navigation.Options, OnCommit).ConfigureAwait(false);
            // Script-free pages skip the progressive path: OnCommit never
            // fires, so commit on a successful settle instead. Cancelled or
            // failed loads that never first-painted stay out of history.
            if (result.IsOk)
            {
                Commit();
            }

            return result;
        }).ConfigureAwait(false);
    }

    public Task<Result<LaidOutPage, RenderError>> BackInteractiveAsync(
        RenderOptions options,
        CancellationToken ct = default,
        Action<LaidOutPage>? onFirstPaint = null)
    {
        var (url, request, traversal) = BeginTraversal(options, static h => h.Back());
        return TrackAsync("back", url, () => _engine.LayoutHistoryEntryAsync(url, request, traversal, _http, onFirstPaint, ct));
    }

    public Task<Result<LaidOutPage, RenderError>> ForwardInteractiveAsync(
        RenderOptions options,
        CancellationToken ct = default,
        Action<LaidOutPage>? onFirstPaint = null)
    {
        var (url, request, traversal) = BeginTraversal(options, static h => h.Forward());
        return TrackAsync("forward", url, () => _engine.LayoutHistoryEntryAsync(url, request, traversal, _http, onFirstPaint, ct));
    }

    public Task<Result<LaidOutPage, RenderError>> ReloadInteractiveAsync(
        RenderOptions options,
        CancellationToken ct = default,
        Action<LaidOutPage>? onFirstPaint = null)
    {
        var (url, request, traversal) = BeginTraversal(options, static h => h.Reload());
        return TrackAsync("reload", url, () => _engine.LayoutHistoryEntryAsync(url, request, traversal, _http, onFirstPaint, ct));
    }

    /// <summary>
    /// Reflows <paramref name="page"/> at a new viewport size without touching
    /// the network or history — used when the shell window resizes. Returns a
    /// fresh page reusing the existing document/resources; the caller shows it
    /// and disposes the old one. See <see cref="StarlingEngine.RelayoutPage"/>.
    /// </summary>
    public LaidOutPage RelayoutCurrent(LaidOutPage page, RenderOptions options)
        => _engine.RelayoutPage(page, options);

    /// <summary>Advance the page's animation/transition clocks to
    /// <paramref name="nowMs"/> (and import script animations) so the next
    /// render samples the animated values.</summary>
    public void PrepareAnimationFrame(LaidOutPage page, long nowMs)
        => _engine.PrepareAnimationFrame(page, nowMs);

    /// <summary>True while the page has an in-flight animation or transition.</summary>
    public bool HasActiveAnimations(LaidOutPage page)
        => _engine.HasActiveAnimations(page);

    /// <summary>
    /// Capture <paramref name="page"/> to a PNG at <paramref name="outputPath"/>.
    /// Pass-through to <see cref="StarlingEngine.CaptureToPng"/> — used by the
    /// shell's MCP screenshot tool. Synchronous: callers
    /// marshal to the UI thread.
    /// </summary>
    public RenderOutcome CaptureToPng(LaidOutPage page, string outputPath, long nowMs = 0, bool fullPage = true)
        => _engine.CaptureToPng(page, outputPath, nowMs, fullPage);

    /// <summary>Pass-through to <see cref="StarlingEngine.RenderViewport"/>.</summary>
    public Starling.Common.Image.RenderedBitmap RenderViewport(LaidOutPage page, float scale)
        => _engine.RenderViewport(page, scale);

    public Task<Result<RenderOutcome, RenderError>> BackAsync(
        RenderOptions options,
        string outputPath,
        CancellationToken ct = default)
    {
        var (url, _, traversal) = BeginTraversal(options, static h => h.Back());
        return TrackAsync("back", url, () => _engine.RenderAsync(url, traversal, outputPath, ct));
    }

    public Task<Result<RenderOutcome, RenderError>> ForwardAsync(
        RenderOptions options,
        string outputPath,
        CancellationToken ct = default)
    {
        var (url, _, traversal) = BeginTraversal(options, static h => h.Forward());
        return TrackAsync("forward", url, () => _engine.RenderAsync(url, traversal, outputPath, ct));
    }

    public Task<Result<RenderOutcome, RenderError>> ReloadAsync(
        RenderOptions options,
        string outputPath,
        CancellationToken ct = default)
    {
        var (url, _, traversal) = BeginTraversal(options, static h => h.Reload());
        return TrackAsync("reload", url, () => _engine.RenderAsync(url, traversal, outputPath, ct));
    }

    public void Dispose()
    {
        // Tear down the session-scoped client and its live connections. Pages
        // returned by interactive navigations do not own this client (they were
        // handed null), so disposing here is the single owning release.
        _http.Dispose();
    }

    /// <summary>
    /// Wraps a navigation operation in a "session" span, tags the URL,
    /// increments per-op counters, and surfaces error status on the active
    /// activity. Returns the underlying result unchanged.
    /// </summary>
    private async Task<Result<T, RenderError>> TrackAsync<T>(
        string op,
        string? url,
        Func<Task<Result<T, RenderError>>> work)
    {
        using var span = StarlingTelemetry.Span("session", op);
        if (!string.IsNullOrEmpty(url))
        {
            Activity.Current?.SetTag("http.url", url);
        }

        StarlingTelemetry.Counter("session.navigations", 1);

        var result = await work().ConfigureAwait(false);
        if (result.IsErr)
        {
            StarlingTelemetry.Counter("session.navigation_failures", 1);
            BrowserSessionLog.NavigationFailed(_log, op, result.Error.Message);
            Activity.Current?.SetStatus(ActivityStatusCode.Error, result.Error.Message);
        }
        return result;
    }

    private ILogger _log => _loggerFactory.CreateLogger<BrowserSession>();
}

internal static partial class BrowserSessionLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "{Op} failed: {Message}")]
    public static partial void NavigationFailed(ILogger logger, string op, string message);
}
