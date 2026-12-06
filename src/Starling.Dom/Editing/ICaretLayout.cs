// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>Caret geometry that only layout knows. The engine supplies it; editing moves by
/// line and line boundary with it, and falls back to line breaks and blocks without it.
/// Coordinates are document CSS pixels.</summary>
public interface ICaretLayout
{
    /// <summary>The caret rectangle at <paramref name="point"/>, or null when the point has no
    /// rendered caret position. <paramref name="affinity"/> picks the earlier line where the
    /// point is both the end of one line and the start of the next.</summary>
    CaretRect? GetCaretRect(DomPoint point, CaretAffinity affinity);

    /// <summary>The caret position inside <paramref name="root"/> nearest to a point, preferring
    /// the line that holds it, or null when <paramref name="root"/> renders nothing. The
    /// affinity is upstream when the position ends the line under the point but would draw at
    /// the start of the next line.</summary>
    CaretPosition? GetPositionFromPoint(Element root, double x, double y);

    /// <summary>The laid-out lines of text control <paramref name="control"/>, or null when it
    /// has none.</summary>
    TextControlView? GetTextControlView(Element control);
}

/// <summary>Which line a caret position belongs to where a soft wrap makes one DOM position
/// both the end of a line and the start of the next. Downstream, the default, is the later
/// line.</summary>
public enum CaretAffinity
{
    Downstream = 0,
    Upstream = 1,
}

/// <summary>A DOM position with the line it is drawn on.</summary>
public readonly record struct CaretPosition(DomPoint Point, CaretAffinity Affinity);

/// <summary>A caret's left edge, top and line height, in document CSS pixels.</summary>
public readonly record struct CaretRect(double X, double Y, double Height)
{
    public double Bottom => Y + Height;
}
