// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Paint;
using Starling.Paint.Canvas;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Engine;

/// <summary>The canvas host of one page: CPU rasterization with the page's
/// fonts, and the page's fetched <c>&lt;img&gt;</c> images.</summary>
internal static class EngineCanvasHost
{
    public static CanvasHost Create(ImageFetcher images, FontFaceRegistry webFonts, StarlingUrl documentUrl)
    {
        var documentOrigin = UrlComponents.Origin(documentUrl);
        return new CanvasHost(new ImageSharpCanvasRasterizer(webFonts), element =>
            images.TryResolve(element, out var resolved)
                ? new CanvasImage(resolved.Source, IsSameOrigin(element, documentUrl, documentOrigin))
                : null);
    }

    // The fetcher does not record which candidate it loaded or use CORS. An
    // image counts as same-origin only when its src is a data: URL or has the
    // document's origin and no srcset or <picture> could have chosen another.
    private static bool IsSameOrigin(Element image, StarlingUrl documentUrl, string documentOrigin)
    {
        if (image.HasAttribute("srcset") || image.ParentElement is { LocalName: "picture" } || image.GetAttribute("src") is not { } src)
        {
            return false;
        }

        if (UrlParser.Parse(src.Trim(), documentUrl) is not { IsOk: true } parsed)
        {
            return false;
        }

        return parsed.Value.IsData || (documentOrigin != "null" && UrlComponents.Origin(parsed.Value) == documentOrigin);
    }
}
