// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using Starling.Css.Values;
using Starling.Layout.Text;

namespace Starling.Paint;

/// <summary>
/// Font metrics from the fonts layout measures text with, so a <c>ch</c>
/// length is the advance of "0", an <c>ex</c> the x-height of the used
/// font, and <c>line-height: normal</c> the height layout gives a line
/// (CSS Values 4 §6.1.1). The other metrics keep the <see cref="HeuristicFontMetricsProvider"/> ratios.
/// </summary>
internal sealed class MeasuredFontMetricsProvider(Func<ITextMeasurer> measurer) : IFontMetricsProvider
{
    private static readonly HeuristicFontMetricsProvider s_heuristic = new();

    private readonly ConcurrentDictionary<(string Family, double SizePx, string Style, double Weight, double? OpticalSizePx), FontMetrics> _cache = new();

    public FontMetrics Resolve(string fontFamily, double fontSizePx, string fontStyle, double fontWeight, double? opticalSizePx)
        => _cache.GetOrAdd((fontFamily, fontSizePx, fontStyle, fontWeight, opticalSizePx), Measure);

    private FontMetrics Measure((string Family, double SizePx, string Style, double Weight, double? OpticalSizePx) key)
    {
        // Sorted by tag, as FontSpec.FromStyle builds them, so the '0' is
        // measured with the face instance the text uses.
        FontVariation[] variations = key.OpticalSizePx is { } opsz
            ? [new FontVariation("opsz", (float)opsz), new FontVariation("wght", (float)key.Weight)]
            : [new FontVariation("wght", (float)key.Weight)];
        var spec = new FontSpec(
            [key.Family],
            Bold: key.Weight >= 600,
            Italic: key.Style is "italic" or "oblique",
            Variations: variations);
        return s_heuristic.Resolve(key.Family, key.SizePx, key.Style, key.Weight, key.OpticalSizePx) with
        {
            ZeroAdvancePx = measurer().MeasureWidth("0", key.SizePx, spec),
            XHeightPx = measurer().XHeight(key.SizePx, spec),
            NormalLineHeightPx = measurer().NormalLineHeight(key.SizePx, spec),
        };
    }
}
