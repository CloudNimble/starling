// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>Caret geometry that only layout knows. The engine supplies it; editing moves by
/// line and line boundary with it, and falls back to line breaks and blocks without it.
/// Coordinates are document CSS pixels.</summary>
public interface ICaretLayout
{
    /// <summary>The caret rectangle at <paramref name="point"/>, or null when the point has no
    /// rendered caret position.</summary>
    CaretRect? GetCaretRect(DomPoint point);

    /// <summary>The caret position inside <paramref name="root"/> nearest to a point, preferring
    /// the line that holds it, or null when <paramref name="root"/> renders nothing.</summary>
    DomPoint? GetPositionFromPoint(Element root, double x, double y);
}

/// <summary>A caret's left edge, top and line height, in document CSS pixels.</summary>
public readonly record struct CaretRect(double X, double Y, double Height)
{
    public double Bottom => Y + Height;
}
