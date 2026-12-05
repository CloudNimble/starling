// SPDX-License-Identifier: Apache-2.0
namespace Starling.Common.Canvas;

/// <summary>
/// A resolved canvas font. <see cref="SizePx"/> is positive and finite and
/// <see cref="Weight"/> is in 1..1000. <see cref="Families"/> may hold CSS
/// generic family names.
/// </summary>
public sealed record CanvasFont(IReadOnlyList<string> Families, double SizePx, int Weight, bool Italic);

/// <summary>Text layout settings that do not belong to the font. Spacing is
/// in CSS pixels.</summary>
public sealed record CanvasTextOptions(bool RightToLeft, double LetterSpacing, double WordSpacing, bool Kerning);

/// <summary>
/// Metrics of a run of text laid out from x = 0 with its alphabetic baseline
/// at y = 0. Horizontal distances grow to the right and vertical ones grow
/// upward, so a descent below the baseline is positive in the descent fields.
/// </summary>
public sealed record CanvasTextMeasure
{
    public required double Advance { get; init; }

    /// <summary>How far the ink extends left of x = 0.</summary>
    public required double InkLeft { get; init; }

    /// <summary>How far the ink extends right of x = 0.</summary>
    public required double InkRight { get; init; }

    public required double InkAscent { get; init; }

    public required double InkDescent { get; init; }

    public required double FontAscent { get; init; }

    public required double FontDescent { get; init; }

    public required double EmAscent { get; init; }

    public required double EmDescent { get; init; }

    /// <summary>The hanging baseline above the alphabetic baseline.</summary>
    public required double HangingBaseline { get; init; }

    /// <summary>The ideographic baseline below the alphabetic baseline.</summary>
    public required double IdeographicBaseline { get; init; }
}

/// <summary>
/// Text placed for drawing. (<see cref="X"/>, <see cref="Y"/>) is the left end
/// of the alphabetic baseline in user space. <see cref="ScaleX"/> in (0, 1]
/// condenses the run horizontally about <see cref="X"/>.
/// </summary>
public sealed record CanvasTextRun(string Text, CanvasFont Font, CanvasTextOptions Options, double X, double Y, double ScaleX);
