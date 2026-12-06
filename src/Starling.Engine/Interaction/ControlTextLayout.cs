// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Layout.Box;

namespace Starling.Engine;

/// <summary>The laid-out lines of a text control's value, in document coordinates: the one source that
/// caret and selection paint, hit testing and caret placement read. Layout gives each line one fragment
/// of the value run whose text indexes the value one character for one from <see cref="ControlTextLine.Start"/>;
/// a line break between lines is one value character that no fragment shows. A single-line input has one
/// line, and an empty value has none.</summary>
internal sealed class ControlTextLayout
{
    // The value of a password control, whose shown text has one mask character per code point; null for
    // other controls, whose shown text indexes the value one for one.
    private readonly string? _masked;

    private ControlTextLayout(Box control, double originX, double originY, IReadOnlyList<ControlTextLine> lines, string? masked)
    {
        _masked = masked;
        Control = control;
        OriginX = originX;
        OriginY = originY;
        Lines = lines;
    }

    /// <summary>The control's box, whose border-box origin is (<see cref="OriginX"/>, <see cref="OriginY"/>).</summary>
    public Box Control { get; }

    public double OriginX { get; }

    public double OriginY { get; }

    /// <summary>The lines in value order.</summary>
    public IReadOnlyList<ControlTextLine> Lines { get; }

    public double ContentLeft => OriginX + Control.Border.Left + Control.Padding.Left;

    public double ContentTop => OriginY + Control.Border.Top + Control.Padding.Top;

    public double ContentWidth => Math.Max(0, Control.Frame.Width - Control.Border.Horizontal - Control.Padding.Horizontal);

    public double ContentHeight => Math.Max(0, Control.Frame.Height - Control.Border.Vertical - Control.Padding.Vertical);

    /// <summary>The widest line's width, which bounds horizontal scrolling.</summary>
    public double ContentExtent
    {
        get
        {
            var widest = 0d;
            foreach (var line in Lines)
            {
                widest = Math.Max(widest, line.Placed.Width);
            }

            return widest;
        }
    }

    /// <summary>The layout of <paramref name="control"/>'s value, or null when the control has no box.</summary>
    public static ControlTextLayout? Find(BlockBox root, Element control)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(control);
        return Search(root, 0, 0);

        ControlTextLayout? Search(Box box, double originX, double originY)
        {
            var frameX = originX + box.Frame.X;
            var frameY = originY + box.Frame.Y;
            var contentX = frameX + box.Border.Left + box.Padding.Left;
            var contentY = frameY + box.Border.Top + box.Padding.Top;
            if (ReferenceEquals(box.Element, control))
            {
                var lines = new List<ControlTextLine>();
                var value = HtmlFormControls.EditText(control);
                CollectLines(box, contentX, contentY, value, lines);
                var masked = control.LocalName == "input" && HtmlFormControls.InputType(control) == "password" ? value : null;
                return new ControlTextLayout(box, frameX, frameY, lines, masked);
            }

            foreach (var child in box.Children)
            {
                if (Search(child, contentX, contentY) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }

    /// <summary>The caret rectangle at value <paramref name="offset"/> with the value scrolled left by
    /// <paramref name="scrollX"/>. An empty value puts it at the content box's start.</summary>
    public CaretRect CaretRect(int offset, double scrollX)
    {
        offset = Shown(offset);
        if (LineAt(offset) is not { } line)
        {
            return new CaretRect(ContentLeft, ContentTop, ContentHeight);
        }

        var placed = line.Placed;
        return new CaretRect(placed.X - scrollX + XIn(line, offset), placed.Y, placed.Height);
    }

    /// <summary>The value offset nearest the document point (<paramref name="x"/>, <paramref name="y"/>) with the
    /// value scrolled left by <paramref name="scrollX"/>: on the line nearest the point, at the character boundary
    /// nearest it.</summary>
    public int OffsetAt(double x, double y, double scrollX)
    {
        if (Lines.Count == 0)
        {
            return 0;
        }

        var best = Lines[0];
        var bestDistance = double.MaxValue;
        foreach (var line in Lines)
        {
            var top = line.Placed.Y;
            var distance = y < top ? top - y : y >= top + line.Placed.Height ? y - (top + line.Placed.Height) + 1 : 0;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = line;
            }
        }

        var shifted = best.Placed with { X = best.Placed.X - scrollX };
        var caret = SelectionModel.CaretFromPoint([shifted], x, shifted.Y + shifted.Height / 2);
        return ValueOffset(best.Start + (caret.IsValid ? caret.CharOffset : 0));
    }

    /// <summary>The highlighted extent of value range [<paramref name="start"/>, <paramref name="end"/>) on each
    /// line it crosses, relative to the line's fragment start and before scrolling.</summary>
    public IEnumerable<(ControlTextLine Line, double Left, double Right)> Spans(int start, int end)
    {
        start = Shown(start);
        end = Shown(end);
        foreach (var line in Lines)
        {
            var from = Math.Max(start, line.Start);
            var to = Math.Min(end, line.End);
            if (from < to)
            {
                yield return (line, XIn(line, from), XIn(line, to));
            }
        }
    }

    private int Shown(int valueOffset) => _masked is null ? valueOffset : PasswordMask.Length(_masked.AsSpan(0, Math.Clamp(valueOffset, 0, _masked.Length)));

    private int ValueOffset(int shown) => _masked is null ? shown : PasswordMask.ValueOffset(_masked, shown);

    // The line that shows the caret at offset: the first whose range holds it.
    private ControlTextLine? LineAt(int offset)
    {
        ControlTextLine? last = null;
        foreach (var line in Lines)
        {
            if (offset <= line.End)
            {
                return line;
            }

            last = line;
        }

        return last;
    }

    private static double XIn(ControlTextLine line, int offset)
        => SelectionModel.XAt(line.Placed, Math.Clamp(offset - line.Start, 0, line.Placed.Text.Length));

    // The value run's fragments, one per line, which a blockified control wraps in an anonymous block.
    private static void CollectLines(Box box, double contentX, double contentY, string value, List<ControlTextLine> lines)
    {
        foreach (var child in box.Children)
        {
            if (child is TextBox { IsPlaceholder: false } text)
            {
                var originX = contentX + text.Frame.X;
                var originY = contentY + text.Frame.Y;
                var cursor = lines.Count == 0 ? 0 : lines[^1].End;
                for (var index = 0; index < text.Fragments.Count; index++)
                {
                    if (lines.Count > 0 && cursor < value.Length && value[cursor] == '\n')
                    {
                        cursor++;
                    }

                    var fragment = text.Fragments[index];
                    var placed = new BoxHitTester.PlacedFragment(originX + fragment.X, originY + fragment.Y, fragment.Width,
                        fragment.Height, fragment.Text, fragment.Shaped);
                    lines.Add(new ControlTextLine(new CaretGeometry.RunFragment(text, index, originX, originY), cursor, placed));
                    cursor += fragment.Text.Length;
                }
            }
            else if (child is not TextBox && child.Element is null)
            {
                CollectLines(child, contentX + child.Frame.X + child.Border.Left + child.Padding.Left,
                    contentY + child.Frame.Y + child.Border.Top + child.Padding.Top, value, lines);
            }
        }
    }
}

/// <summary>One line of a text control's value: fragment <see cref="CaretGeometry.RunFragment.Index"/> of the
/// value run, showing value offsets [<see cref="Start"/>, <see cref="End"/>), placed unscrolled in document
/// coordinates.</summary>
internal readonly record struct ControlTextLine(CaretGeometry.RunFragment Run, int Start, BoxHitTester.PlacedFragment Placed)
{
    public int End => Start + Placed.Text.Length;
}
