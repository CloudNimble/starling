// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using Starling.Css.Values;
using Starling.Layout.Text;

namespace Starling.Paint;

/// <summary>
/// Font metrics from the fonts layout measures text with, so a <c>ch</c>
/// length is the advance of "0" in the used font (CSS Values 4 §6.1.1).
/// The other metrics keep the <see cref="HeuristicFontMetricsProvider"/> ratios.
/// </summary>
internal sealed class MeasuredFontMetricsProvider(Func<ITextMeasurer> measurer) : IFontMetricsProvider
{
    private static readonly HeuristicFontMetricsProvider s_heuristic = new();

    private readonly ConcurrentDictionary<(string Family, double SizePx, string Style, double Weight), FontMetrics> _cache = new();

    public FontMetrics Resolve(string fontFamily, double fontSizePx, string fontStyle, double fontWeight)
        => _cache.GetOrAdd((fontFamily, fontSizePx, fontStyle, fontWeight), Measure);

    private FontMetrics Measure((string Family, double SizePx, string Style, double Weight) key)
    {
        var spec = new FontSpec(
            [key.Family],
            Bold: key.Weight >= 600,
            Italic: key.Style is "italic" or "oblique",
            Variations: [new FontVariation("wght", (float)key.Weight)]);
        return s_heuristic.Resolve(key.Family, key.SizePx, key.Style, key.Weight) with
        {
            ZeroAdvancePx = measurer().MeasureWidth("0", key.SizePx, spec),
        };
    }
}
