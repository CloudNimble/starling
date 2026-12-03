// SPDX-License-Identifier: Apache-2.0
namespace Starling.Html;

public static class CanvasTextMetrics
{
    // The text-only canvas uses half the CSS font size as its average glyph advance.
    public static double MeasureWidth(string text, string? font) =>
        text.Length * ((font is null ? null : ParseFontPx(font)) ?? 10) * 0.5;
    private static double? ParseFontPx(string font)
    {
        var idx = font.IndexOf("px", StringComparison.OrdinalIgnoreCase);
        if (idx <= 0)
        {
            return null;
        }

        var start = idx;
        while (start > 0 && (char.IsDigit(font[start - 1]) || font[start - 1] == '.'))
        {
            start--;
        }

        return double.TryParse(font.AsSpan(start, idx - start),
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
