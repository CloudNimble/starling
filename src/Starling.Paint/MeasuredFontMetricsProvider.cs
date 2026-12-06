// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using Starling.Css.FontLoading;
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
        // Built as FontSpec.FromStyle builds it, so the '0' is measured with
        // the face instance the text uses.
        FontVariation[] variations = key.OpticalSizePx is { } opsz ? [new FontVariation("opsz", (float)opsz)] : [];
        var style = key.Style switch
        {
            "italic" => FontStyleRequest.Italic,
            "oblique" => FontStyleRequest.Oblique(FontStyleRequest.DefaultObliqueAngle),
            _ => FontStyleRequest.Normal,
        };
        var spec = new FontSpec([key.Family], new FontSelection((float)key.Weight, 100f, style), variations);
        return s_heuristic.Resolve(key.Family, key.SizePx, key.Style, key.Weight, key.OpticalSizePx) with
        {
            ZeroAdvancePx = measurer().MeasureWidth("0", key.SizePx, spec),
            XHeightPx = measurer().XHeight(key.SizePx, spec),
            NormalLineHeightPx = measurer().NormalLineHeight(key.SizePx, spec),
        };
    }
}
