using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Starling.Common.Diagnostics;

using Starling.Css.FontFace;
using Starling.Css.FontLoading;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Net;
using Starling.Paint;
using Starling.Url;
using CssFontFace = Starling.Css.FontLoading.FontFace;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

/// <summary>
/// Walks the document's parsed stylesheets, extracts every
/// <c>@font-face</c> rule, fetches each rule's <c>url()</c> sources, and
/// loads them as typefaces into a <see cref="FontFaceRegistry"/>. The
/// registry is then passed to the painter so the cascade's font-family
/// declarations can resolve to web fonts before falling back to system
/// faces. Fail-soft: a missing or unreadable font drops the source and
/// tries the next entry in the same <c>@font-face</c> block.
/// </summary>
internal sealed class FontFaceFetcher : IDisposable
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _log;
    private readonly Func<StarlingHttpClient> _httpFactory;
    // Concurrent because FetchAllAsync warms the url() fetches in parallel;
    // their cache writes (on the network continuation) can race.
    private readonly ConcurrentDictionary<string, byte[]> _byUrl = new(StringComparer.Ordinal);
    private StarlingHttpClient? _sharedHttp;
    private readonly bool _ownsHttp;

    public FontFaceFetcher(ILoggerFactory loggerFactory, Func<StarlingHttpClient> httpFactory)
    {
        _loggerFactory = loggerFactory;
        _log = _loggerFactory.CreateLogger<FontFaceFetcher>();
        _httpFactory = httpFactory;
        _ownsHttp = true;
    }

    /// <summary>
    /// Use a caller-owned <see cref="StarlingHttpClient"/> so resource fetches
    /// share one connection pool — same-origin requests reuse the keep-alive
    /// transport instead of paying a fresh DNS+TCP+TLS handshake each time. The
    /// shared client is owned by the caller and is not disposed by this fetcher.
    /// </summary>
    public FontFaceFetcher(ILoggerFactory loggerFactory, StarlingHttpClient sharedHttp)
    {
        _loggerFactory = loggerFactory;
        _log = _loggerFactory.CreateLogger<FontFaceFetcher>();
        _sharedHttp = sharedHttp;
        _httpFactory = () => sharedHttp;
        _ownsHttp = false;
    }

    /// <summary>
    /// Resolves every <c>@font-face</c> in <paramref name="sheets"/> and registers
    /// the loaded typefaces under <paramref name="registry"/>. Each sheet entry
    /// carries its own base URL so relative <c>url()</c> values resolve against
    /// the sheet that declared them, not the document (per CSS Cascade §4).
    /// </summary>
    /// <returns>Each rule with whether one of its sources loaded, in document order.</returns>
    public async Task<IReadOnlyList<(FontFaceRule Rule, bool Loaded)>> FetchAllAsync(
        IEnumerable<(StyleSheet Sheet, StarlingUrl? BaseUrl)> sheets,
        MediaContext media,
        FontFaceRegistry registry,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(registry);

        // Flatten every @font-face rule with the base URL of the sheet that
        // declared it, enumerating the (possibly lazily-parsed) sheet sequence
        // exactly once.
        var rules = new List<(FontFaceRule Rule, StarlingUrl? BaseUrl)>();
        foreach (var (sheet, baseUrl) in sheets)
        {
            foreach (var rule in FontFaceParser.ParseAll(sheet, media))
            {
                rules.Add((rule, baseUrl));
            }
        }

        if (rules.Count == 0)
        {
            return [];
        }

        // Pass 1: kick off the network fetch for each rule's first usable url()
        // source in parallel, so a page with N web fonts pays one wave of
        // round-trips instead of N sequential ones. A @font-face `src` is a
        // fallback chain (first entry that loads wins), and authors put the
        // preferred format first, so warming the first readable url() covers the
        // common single-round-trip case; the byte cache (keyed by absolute URL)
        // then lets pass 2 resolve from memory. A rare validation miss in pass 2
        // falls back to fetching the next entry on demand.
        var warm = new List<Task>();
        foreach (var (rule, baseUrl) in rules)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var source in rule.Sources)
            {
                if (source is not UrlFontSource url || !IsSupported(url))
                {
                    continue;
                }

                warm.Add(FetchBytesAsync(url.Url, baseUrl, ct));
                break; // the remaining url() entries are fallbacks
            }
        }
        if (warm.Count > 0)
        {
            await Task.WhenAll(warm).ConfigureAwait(false);
        }

        // Pass 2: resolve + register each rule in document order. Registration
        // mutates the (non-thread-safe) FontFaceRegistry, so it stays
        // single-threaded; the warm-up above has populated the byte cache, so
        // this reads bytes and registers without re-hitting the network.
        var outcomes = new List<(FontFaceRule Rule, bool Loaded)>(rules.Count);
        foreach (var (rule, baseUrl) in rules)
        {
            ct.ThrowIfCancellationRequested();
            outcomes.Add((rule, await RegisterAsync(rule, baseUrl, registry, ct).ConfigureAwait(false)));
        }

        return outcomes;
    }

    /// <summary>
    /// Records each outcome on the matching CSS-connected <c>FontFace</c> of
    /// <paramref name="document"/>, so <c>document.fonts</c> reports the
    /// engine's loads. A face matches a rule with the same family and
    /// <c>src</c> list. Call before page script runs.
    /// </summary>
    public static void RecordOutcomes(Document document, IReadOnlyList<(FontFaceRule Rule, bool Loaded)> outcomes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(outcomes);
        if (outcomes.Count == 0)
        {
            return;
        }

        foreach (var face in document.Fonts.Entries)
        {
            if (!face.IsCssConnected)
            {
                continue;
            }

            foreach (var (rule, loaded) in outcomes)
            {
                if (string.Equals(rule.FamilyName, face.FamilyName, StringComparison.OrdinalIgnoreCase)
                    && rule.Sources.SequenceEqual(face.Sources))
                {
                    face.RecordUserAgentLoad(loaded);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Loads the CSS-connected faces of <paramref name="document"/> that are
    /// still unloaded and whose family text layout asked for (CSS Font Loading 3
    /// §2.2: the user agent loads a face when it is needed to render content).
    /// Each face tries its sources in order and settles as <c>loaded</c> only
    /// when <paramref name="registry"/> decodes the data. Call between script
    /// session pumps.
    /// </summary>
    /// <returns>True when at least one load ran.</returns>
    public async Task<bool> LoadRequestedFacesAsync(Document document, FontFaceRegistry registry, StarlingUrl baseUrl, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(baseUrl);

        var faces = new List<CssFontFace>();
        foreach (var face in document.Fonts.Entries)
        {
            if (face.IsCssConnected && face.Status == FontFaceLoadStatus.Unloaded
                && registry.WasRequested(face.FamilyName) && face.TryBeginLoad())
            {
                faces.Add(face);
            }
        }

        foreach (var face in faces)
        {
            var sheetBase = face.BaseUrl is { } sheetUrl && UrlParser.Parse(sheetUrl) is { IsOk: true } parsed ? parsed.Value : baseUrl;
            if (!await LoadFaceAsync(face, sheetBase, registry, ct).ConfigureAwait(false))
            {
                face.FailLoad();
            }
        }

        return faces.Count > 0;
    }

    private async Task<bool> LoadFaceAsync(CssFontFace face, StarlingUrl baseUrl, FontFaceRegistry registry, CancellationToken ct)
    {
        foreach (var source in face.Sources)
        {
            ct.ThrowIfCancellationRequested();
            if (source is LocalFontSource local
                && registry.TryAddLocal(face.FamilyName, face.IsBold, face.IsItalic, local.Name, face.UnicodeRanges))
            {
                face.RecordUserAgentLoad(loaded: true);
                return true;
            }

            if (source is UrlFontSource url && IsSupported(url)
                && await FetchBytesAsync(url.Url, baseUrl, ct).ConfigureAwait(false) is { } bytes
                && face.CompleteLoad(bytes, registry.CanDecode))
            {
                StarlingTelemetry.Counter("engine.fetch.font", 1);
                return true;
            }
        }

        return false;
    }

    private async Task<bool> RegisterAsync(
        FontFaceRule rule,
        StarlingUrl? baseUrl,
        FontFaceRegistry registry,
        CancellationToken ct)
    {
        // CSS Fonts 4 §4.3: the user agent tries each entry in `src` in order
        // and uses the first that loads. A source in a format or tech this
        // engine does not support is skipped without a request.
        var triedUrl = false;
        foreach (var source in rule.Sources)
        {
            if (source is LocalFontSource local
                && registry.TryAddLocal(rule.FamilyName, rule.Bold, rule.Italic, local.Name, rule.UnicodeRange))
            {
                return true;
            }

            if (source is not UrlFontSource url || !IsSupported(url))
            {
                continue;
            }

            triedUrl = true;
            var bytes = await FetchBytesAsync(url.Url, baseUrl, ct).ConfigureAwait(false);
            if (bytes is null)
            {
                continue;
            }

            if (registry.TryAdd(rule.FamilyName, rule.Bold, rule.Italic, bytes, rule.UnicodeRange))
            {
                StarlingTelemetry.Counter("engine.fetch.font", 1);
                return true;
            }

            FontFaceFetcherLog.FontDecodeFailed(_log, ResolveAbsolute(url.Url, baseUrl)?.ToString() ?? url.Url);
        }

        if (triedUrl)
        {
            FontFaceFetcherLog.FontFaceNoUsableSource(_log, rule.FamilyName);
        }
        else
        {
            FontFaceFetcherLog.FontFaceNoSupportedSource(_log, rule.FamilyName);
        }

        return false;
    }

    private static bool IsSupported(UrlFontSource source) => FontSourceSupport.IsSupported(source);

    private async Task<byte[]?> FetchBytesAsync(string href, StarlingUrl? baseUrl, CancellationToken ct)
    {
        var absolute = ResolveAbsolute(href, baseUrl);
        if (absolute is null)
        {
            FontFaceFetcherLog.CannotResolveFontUrl(_log, href);
            return null;
        }

        var key = absolute.ToString();
        if (_byUrl.TryGetValue(key, out var cached))
        {
            return cached;
        }

        using var _ = StarlingTelemetry.Span("engine", "fetch_font");
        Activity.Current?.SetTag("url", key);

        try
        {
            byte[] bytes;
            if (absolute.IsFile)
            {
                var path = absolute.ToFileSystemPath();
                if (!File.Exists(path))
                {
                    FontFaceFetcherLog.MissingLocalFont(_log, path);
                    StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
                    return null;
                }
                bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            }
            else if (absolute.IsHttp || absolute.IsHttps || absolute.IsBlob)
            {
                _sharedHttp ??= _httpFactory();
                var response = await _sharedHttp.GetAsync(absolute, ct).ConfigureAwait(false);
                if (response.IsErr)
                {
                    FontFaceFetcherLog.FontFetchFailed(_log, absolute.ToString(), response.Error.ToString());
                    StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
                    return null;
                }
                if (response.Value.StatusCode is < 200 or >= 400)
                {
                    FontFaceFetcherLog.FontFetchHttpError(_log, response.Value.StatusCode, absolute.ToString());
                    StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
                    return null;
                }
                bytes = response.Value.Body.ToArray();
            }
            else if (absolute.IsData)
            {
                if (!DataUrl.TryDecode(absolute, out var payload))
                {
                    StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
                    return null;
                }

                bytes = payload.Bytes;
            }
            else
            {
                FontFaceFetcherLog.UnsupportedFontScheme(_log, absolute.Scheme);
                StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
                return null;
            }

            Activity.Current?.SetTag("bytes", bytes.Length);
            _byUrl[key] = bytes;
            return bytes;
        }
        catch (IOException ex)
        {
            FontFaceFetcherLog.FontReadFailed(_log, ex, absolute.ToString());
            StarlingTelemetry.Counter("engine.fetch.font.failed", 1);
            return null;
        }
    }

    private static StarlingUrl? ResolveAbsolute(string href, StarlingUrl? baseUrl)
    {
        var parsed = baseUrl is null
            ? UrlParser.Parse(href)
            : UrlParser.Parse(href, baseUrl);
        return parsed.IsOk ? parsed.Value : null;
    }

    public void Dispose()
    {
        _byUrl.Clear();
        if (_ownsHttp)
        {
            _sharedHttp?.Dispose();
        }

        _sharedHttp = null;
    }
}

internal static partial class FontFaceFetcherLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "@font-face '{FamilyName}' did not resolve to a usable source.")]
    public static partial void FontFaceNoUsableSource(ILogger logger, string familyName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "@font-face '{FamilyName}' not loaded: no local() source is installed and no url() source has a supported format and tech.")]
    public static partial void FontFaceNoSupportedSource(ILogger logger, string familyName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Font decode failed {Url}")]
    public static partial void FontDecodeFailed(ILogger logger, string url);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resolve @font-face url('{Href}')")]
    public static partial void CannotResolveFontUrl(ILogger logger, string href);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Missing local font: {Path}")]
    public static partial void MissingLocalFont(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Font fetch failed {Url}: {Error}")]
    public static partial void FontFetchFailed(ILogger logger, string url, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Font fetch HTTP {StatusCode} from {Url}")]
    public static partial void FontFetchHttpError(ILogger logger, int statusCode, string url);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unsupported font scheme '{Scheme}'")]
    public static partial void UnsupportedFontScheme(ILogger logger, string scheme);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Font read failed {Url}")]
    public static partial void FontReadFailed(ILogger logger, Exception ex, string url);
}
