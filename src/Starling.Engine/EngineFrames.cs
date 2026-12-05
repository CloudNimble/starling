// SPDX-License-Identifier: Apache-2.0
using Microsoft.Extensions.Logging;
using Starling.Bindings;
using Starling.Common.Diagnostics;
using Starling.Common.Encoding;
using Starling.Common.Image;
using Starling.Css.FontLoading;
using Starling.Dom;
using Starling.Net;
using Starling.Paint;
using Starling.Url;
using LayoutSize = Starling.Layout.Size;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

public sealed partial class StarlingEngine
{
    // A frame that embeds its own page would otherwise recurse without end.
    private const int MaxFrameDepth = 3;

    /// <summary>
    /// Builds the <see cref="FrameRasterizer"/> for a page at
    /// <paramref name="documentUrl"/>. Each same-origin <c>&lt;iframe src&gt;</c>
    /// child is laid out and painted as its own page at the frame size, with its
    /// own stylesheets, fonts, images and nested frames. Child scripts do not run
    /// here; a child document that the parent's script session already loaded is
    /// painted as it stands. <paramref name="rasterScale"/> is the device pixels per
    /// CSS pixel at which the parent page is painted. The child rasters at it so
    /// the frame is not upscaled.
    /// </summary>
    private FrameRasterizer? CreateFrameRasterizer(
        StarlingUrl documentUrl, RenderOptions options, float rasterScale, StarlingHttpClient http, int depth = 0)
    {
        if (depth >= MaxFrameDepth)
        {
            return null;
        }

        return (frame, url, width, height, ct) =>
            RasterizeFrameAsync(documentUrl, frame, url, width, height, options, rasterScale, http, depth, ct);
    }

    private async Task<DecodedImage?> RasterizeFrameAsync(
        StarlingUrl parentUrl, Element frame, StarlingUrl url, int width, int height,
        RenderOptions options, float rasterScale, StarlingHttpClient http, int depth, CancellationToken ct)
    {
        if (!IsSameOrigin(parentUrl, url))
        {
            return null;
        }

        using var span = StarlingTelemetry.Span("engine", "render_frame");
        try
        {
            var (doc, baseUrl) = LoadedFrameDocument(frame, url)
                ?? await FetchFrameDocumentAsync(url, http, ct).ConfigureAwait(false);
            if (doc is null)
            {
                return null;
            }

            using var images = new ImageFetcher(_loggerFactory, http, ImageLoadLimits.Default, CreateFrameRasterizer(baseUrl, options, rasterScale, http, depth + 1));
            using var stylesheets = new StylesheetFetcher(_loggerFactory, http, baseUrl);
            using var webFonts = new FontFaceRegistry();
            webFonts.Track(doc.Fonts);
            doc.Fonts.Media = Painter.CreateMediaContext(new LayoutSize(width, height), options.PreferredColorScheme, options.DeviceScaleFactor);
            using var fontFaceFetcher = new FontFaceFetcher(_loggerFactory, http, baseUrl);

            async Task FetchSheetsThenFontsAsync()
            {
                await stylesheets.FetchAllAsync(doc, baseUrl: baseUrl, ct).ConfigureAwait(false);
                var fontOutcomes = await fontFaceFetcher
                    .FetchAllAsync(EnumerateAuthorSheets(doc, baseUrl, stylesheets), doc.Fonts.Media, webFonts, ct)
                    .ConfigureAwait(false);
                FontFaceFetcher.RecordOutcomes(doc, fontOutcomes);
            }

            await Task.WhenAll(
                images.FetchAllAsync(doc, baseUrl: baseUrl, width, options.FontSize, options.DeviceScaleFactor, ct),
                FetchSheetsThenFontsAsync()).ConfigureAwait(false);
            await images
                .FetchBackgroundsAsync(doc, EnumerateAuthorSheets(doc, baseUrl, stylesheets), baseUrl, ct)
                .ConfigureAwait(false);

            var root = _painter.LayoutDocument(
                doc,
                new LayoutSize(width, height),
                options.FontSize,
                images,
                stylesheets.Resolve,
                webFonts,
                nowMs: null,
                options.PreferredColorScheme,
                options.DeviceScaleFactor);
            var bitmap = _painter.PaintCpuViewport(
                root, new Starling.Layout.Rect(0, 0, width, height), rasterScale, images, webFonts);
            return DecodedImage.FromBuffer(bitmap.Width, bitmap.Height, bitmap.Rgba);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StarlingEngineFrameLog.FrameLoadFailed(_log, url.ToString(), ex.Message);
            return null;
        }
    }

    private static (Document? Doc, StarlingUrl BaseUrl)? LoadedFrameDocument(Element frame, StarlingUrl url)
    {
        if (IFrameBinding.TryGetContext(frame) is not { } context)
        {
            return null;
        }

        var loadedUrl = UrlParser.Parse(context.DocumentUrl);
        return loadedUrl.IsOk && loadedUrl.Value == url ? (context.Document, url) : null;
    }

    private async Task<(Document? Doc, StarlingUrl BaseUrl)> FetchFrameDocumentAsync(
        StarlingUrl url, StarlingHttpClient http, CancellationToken ct)
    {
        DecodedHtml html;
        var baseUrl = url;
        if (url.IsFile)
        {
            html = HtmlEncodingSniffer.Decode(contentType: null, await File.ReadAllBytesAsync(url.ToFileSystemPath(), ct).ConfigureAwait(false));
        }
        else if (url.IsHttp || url.IsHttps)
        {
            var fetched = await FetchHtmlAsync(url, post: null, http, ct).ConfigureAwait(false);
            if (fetched.IsErr)
            {
                StarlingEngineFrameLog.FrameLoadFailed(_log, url.ToString(), fetched.Error.Message);
                return (null, url);
            }

            html = fetched.Value.Html;
            baseUrl = fetched.Value.FinalUrl;
        }
        else
        {
            return (null, url);
        }

        // Child scripts do not run, so <noscript> content is live markup.
        var doc = Html.HtmlParser.Parse(html.Text, scriptingEnabled: false);
        doc.CharacterSet = html.EncodingName;
        return (doc, baseUrl);
    }

    // Gates painting a frame into the page image only, never script access, so
    // every file: frame of a file: page paints.
    private static bool IsSameOrigin(StarlingUrl a, StarlingUrl b)
    {
        if (!string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (a.IsFile)
        {
            return true;
        }

        return string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
            && (a.Port ?? a.DefaultPort) == (b.Port ?? b.DefaultPort);
    }
}

internal static partial class StarlingEngineFrameLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "iframe load failed: {Url}: {Message}")]
    public static partial void FrameLoadFailed(ILogger logger, string url, string message);
}
