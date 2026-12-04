// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Media;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Paint;

namespace Starling.Engine;

/// <summary>
/// What a layout with no frame timestamp reads besides the viewport. While a
/// page's current value equals the one its box tree was laid out from, the
/// same layout would build the same tree.
/// </summary>
internal sealed record LayoutInputs(
    int DocumentMutationVersion,
    int StyleSheetVersion,
    int LoadedImageCount,
    int WebFontVersion,
    MediaContext Media,
    SelectorMatchContext? Interaction)
{
    public static LayoutInputs Current(Document document, ImageFetcher images, FontFaceRegistry webFonts, StyleEngine style)
        => new(document.MutationVersion, document.StyleSheetVersion, images.LoadedCount, webFonts.Version, style.MediaContext, style.InteractionContext);
}
