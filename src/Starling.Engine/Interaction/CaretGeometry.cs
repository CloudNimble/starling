// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Layout.Box;

namespace Starling.Engine;

/// <summary>Caret positions read from a laid-out box tree, in document CSS pixels. Each text
/// fragment is matched back to the DOM offsets of its text node: layout collapses white space
/// and applies <c>text-transform</c>, so fragment text is aligned with the node's data.</summary>
internal sealed class CaretGeometry : ICaretLayout
{
    private readonly List<Placed> _fragments = [];
    private readonly List<EmptyLine> _emptyBlocks = [];
    private readonly Dictionary<Text, (int First, int Last)> _byText = new(ReferenceEqualityComparer.Instance);
    private readonly BlockBox _root;

    public CaretGeometry(BlockBox root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
        var cursors = new Dictionary<Text, int>(ReferenceEqualityComparer.Instance);
        Collect(root, 0, 0, cursors);
    }

    /// <summary>The text fragments in tree order, each matched to its DOM offsets.</summary>
    internal IReadOnlyList<Placed> Fragments => _fragments;

    public CaretRect? GetCaretRect(DomPoint point, CaretAffinity affinity) => Locate(point, affinity)?.Rect;

    /// <summary>The caret at <paramref name="point"/> with the box it is drawn in: the text run
    /// that holds it, or the block of an empty line.</summary>
    internal LocatedCaret? Locate(DomPoint point, CaretAffinity affinity)
    {
        if (point.Node is Text text && _byText.TryGetValue(text, out var range))
        {
            // Upstream, a position at the start of a wrapped line draws at the end of the line before.
            if (affinity == CaretAffinity.Upstream)
            {
                for (var i = range.First; i < range.Last; i++)
                {
                    var line = _fragments[i];
                    var wrapped = _fragments[i + 1];
                    if (line.DomEnd <= point.Offset && wrapped.DomStart >= point.Offset && wrapped.Fragment.Y > line.Fragment.Y)
                    {
                        var end = line.Fragment;
                        return line.Caret(new CaretRect(end.X + end.Width, end.Y, end.Height));
                    }
                }
            }

            for (var i = range.First; i <= range.Last; i++)
            {
                var placed = _fragments[i];
                if (point.Offset < placed.DomEnd || (point.Offset == placed.DomEnd && (i == range.Last || _fragments[i + 1].DomStart > point.Offset)))
                {
                    var offset = placed.CharOffset(Math.Max(point.Offset, placed.DomStart));
                    var fragment = placed.Fragment;
                    return placed.Caret(new CaretRect(fragment.X + SelectionModel.XAt(fragment, offset), fragment.Y, fragment.Height));
                }
            }

            var lastPlaced = _fragments[range.Last];
            var last = lastPlaced.Fragment;
            return lastPlaced.Caret(new CaretRect(last.X + last.Width, last.Y, last.Height));
        }

        var children = point.Node.ChildNodes.ToList();
        if (point.Offset > 0 && point.Offset <= children.Count && children[point.Offset - 1] is Text before
            && Locate(new DomPoint(before, before.Length), affinity) is { } after)
        {
            return after;
        }

        if (point.Offset < children.Count && children[point.Offset] is Text next
            && Locate(new DomPoint(next, 0), affinity) is { } ahead)
        {
            return ahead;
        }

        for (Node? node = point.Node; node is not null; node = node.ParentNode)
        {
            foreach (var line in _emptyBlocks)
            {
                if (ReferenceEquals(line.Block, node))
                {
                    var rect = line.Rect;
                    return new LocatedCaret(line.Box, line.OriginX, line.OriginY, new CaretRect(rect.X, rect.Y, rect.Height));
                }
            }
        }

        return null;
    }

    public TextControlView? GetTextControlView(Element control)
        => TextControlGeometry.Find(_root, control, scroll: null) is { } geometry
            ? new TextControlView(geometry.Lines, geometry.VisibleHeight)
            : null;

    public CaretPosition? GetPositionFromPoint(Element root, double x, double y)
    {
        var candidates = new List<BoxHitTester.PlacedFragment>();
        var targets = new List<object>();
        foreach (var placed in _fragments)
        {
            if (root.Contains(placed.Text))
            {
                candidates.Add(placed.Fragment);
                targets.Add(placed);
            }
        }

        foreach (var line in _emptyBlocks)
        {
            if (root.Contains(line.Block))
            {
                candidates.Add(line.Rect);
                targets.Add(line.Block);
            }
        }

        var caret = SelectionModel.CaretFromPoint(candidates, x, y);
        if (!caret.IsValid)
        {
            return null;
        }

        switch (targets[caret.FragmentIndex])
        {
            case Placed placed:
                {
                    var point = new DomPoint(placed.Text, placed.DomOffset(caret.CharOffset));
                    var drawn = GetCaretRect(point, CaretAffinity.Downstream);
                    var affinity = drawn is { } rect && rect.Y > placed.Fragment.Y + 0.5 ? CaretAffinity.Upstream : CaretAffinity.Downstream;
                    return new CaretPosition(point, affinity);
                }

            case Element block:
                return new CaretPosition(new DomPoint(block, 0), CaretAffinity.Downstream);
            default:
                return null;
        }
    }

    private void Collect(Box box, double originX, double originY, Dictionary<Text, int> cursors)
    {
        var frameX = originX + box.Frame.X;
        var frameY = originY + box.Frame.Y;
        if (box is TextBox { TextNode: { } text } textBox)
        {
            var cursor = cursors.GetValueOrDefault(text);
            for (var i = 0; i < textBox.Fragments.Count; i++)
            {
                var fragment = textBox.Fragments[i];
                var (start, end) = Align(text.Data, fragment.Text, ref cursor);
                var placed = new BoxHitTester.PlacedFragment(frameX + fragment.X, frameY + fragment.Y, fragment.Width, fragment.Height,
                    fragment.Text, fragment.Shaped);
                _fragments.Add(new Placed(text, start, end, placed, new RunFragment(textBox, i, frameX, frameY)));
                var index = _fragments.Count - 1;
                _byText[text] = _byText.TryGetValue(text, out var range) ? (range.First, index) : (index, index);
            }

            cursors[text] = cursor;
            return;
        }

        if (box is TextBox)
        {
            return;
        }

        var contentX = frameX + box.Border.Left + box.Padding.Left;
        var contentY = frameY + box.Border.Top + box.Padding.Top;
        var before = _fragments.Count;
        foreach (var child in box.Children)
        {
            Collect(child, contentX, contentY, cursors);
        }

        // An empty line, such as a block holding only a placeholder br, has no fragments
        // but still takes a caret.
        if (_fragments.Count == before && box.Element is { } element && box is BlockBox && box.Frame.Height > 0
            && !HasBlockChild(box))
        {
            var height = box.Frame.Height - box.Border.Vertical - box.Padding.Vertical;
            _emptyBlocks.Add(new EmptyLine(element, new BoxHitTester.PlacedFragment(contentX, contentY, 0, Math.Max(height, 1), string.Empty),
                box, frameX, frameY));
        }
    }

    /// <summary>The box of a text control and its value run, or null when the control has no
    /// box. Offsets into the value index the run's single fragment.</summary>
    internal static ControlText? FindControl(BlockBox root, Element control)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Find(root, 0, 0);

        ControlText? Find(Box box, double originX, double originY)
        {
            var frameX = originX + box.Frame.X;
            var frameY = originY + box.Frame.Y;
            var contentX = frameX + box.Border.Left + box.Padding.Left;
            var contentY = frameY + box.Border.Top + box.Padding.Top;
            if (ReferenceEquals(box.Element, control))
            {
                return new ControlText(box, frameX, frameY, ValueRun(box, contentX, contentY));
            }

            foreach (var child in box.Children)
            {
                if (Find(child, contentX, contentY) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }

    // The control's value run, which a blockified control wraps in an anonymous block.
    private static RunFragment? ValueRun(Box box, double contentX, double contentY)
    {
        foreach (var child in box.Children)
        {
            if (child is TextBox { IsPlaceholder: false, Fragments.Count: > 0 } text)
            {
                return new RunFragment(text, 0, contentX + text.Frame.X, contentY + text.Frame.Y);
            }

            if (child is not TextBox && child.Element is null
                && ValueRun(child, contentX + child.Frame.X + child.Border.Left + child.Padding.Left,
                    contentY + child.Frame.Y + child.Border.Top + child.Padding.Top) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>A text control's box with its border-box origin in document coordinates, and
    /// its value run, which is null for an empty value.</summary>
    internal sealed record ControlText(Box Control, double OriginX, double OriginY, RunFragment? Value)
    {
        public double ContentLeft => OriginX + Control.Border.Left + Control.Padding.Left;

        public double ContentTop => OriginY + Control.Border.Top + Control.Padding.Top;

        public double ContentWidth => Math.Max(0, Control.Frame.Width - Control.Border.Horizontal - Control.Padding.Horizontal);

        public double ContentHeight => Math.Max(0, Control.Frame.Height - Control.Border.Vertical - Control.Padding.Vertical);

        /// <summary>The value's fragment placed in document coordinates, shifted left by <paramref name="scrollX"/>.</summary>
        public BoxHitTester.PlacedFragment? PlacedValue(double scrollX)
        {
            if (Value is not { } run)
            {
                return null;
            }

            var fragment = run.Box.Fragments[0];
            return new BoxHitTester.PlacedFragment(run.OriginX + fragment.X - scrollX, run.OriginY + fragment.Y, fragment.Width,
                fragment.Height, fragment.Text, fragment.Shaped);
        }
    }

    private static bool HasBlockChild(Box box)
    {
        foreach (var child in box.Children)
        {
            if (child is BlockBox)
            {
                return true;
            }
        }

        return false;
    }

    // Matches fragment text to the node's data from the cursor on. A collapsed space
    // fragment stands for the whole white-space run it replaced, and collapsed white space
    // before a word was dropped by layout.
    private static (int Start, int End) Align(string data, string fragment, ref int cursor)
    {
        cursor = Math.Min(cursor, data.Length);
        if (fragment.Length > 0 && string.IsNullOrWhiteSpace(fragment))
        {
            var start = cursor;
            if (fragment == " ")
            {
                while (cursor < data.Length && char.IsWhiteSpace(data[cursor]))
                {
                    cursor++;
                }

                cursor = Math.Max(cursor, Math.Min(start + 1, data.Length));
            }
            else
            {
                cursor = Math.Min(cursor + fragment.Length, data.Length);
            }

            return (start, cursor);
        }

        while (cursor < data.Length && data[cursor] is ' ' or '\t' or '\n' or '\r' or '\f')
        {
            cursor++;
        }

        var begin = cursor;
        cursor = Math.Min(cursor + fragment.Length, data.Length);
        return (begin, cursor);
    }

    private sealed record EmptyLine(Element Block, BoxHitTester.PlacedFragment Rect, Box Box, double OriginX, double OriginY);

    /// <summary>A caret rectangle in document coordinates with the box it is drawn in and that
    /// box's border-box origin.</summary>
    internal readonly record struct LocatedCaret(Box Owner, double OwnerX, double OwnerY, CaretRect Rect);

    /// <summary>Fragment <see cref="Index"/> of the text run <see cref="Box"/>, whose border-box
    /// origin is (<see cref="OriginX"/>, <see cref="OriginY"/>) in document coordinates.</summary>
    internal readonly record struct RunFragment(TextBox Box, int Index, double OriginX, double OriginY);

    /// <summary>A fragment that covers the DOM offsets [<see cref="DomStart"/>,
    /// <see cref="DomEnd"/>) of <see cref="Text"/>.</summary>
    internal sealed record Placed(Text Text, int DomStart, int DomEnd, BoxHitTester.PlacedFragment Fragment, RunFragment Run)
    {
        public LocatedCaret Caret(CaretRect rect) => new(Run.Box, Run.OriginX, Run.OriginY, rect);

        // Text transforms can change the length; offsets then scale across the fragment.
        public int DomOffset(int charOffset)
        {
            var length = Fragment.Text.Length;
            if (length == 0 || length == DomEnd - DomStart)
            {
                return Math.Min(DomStart + charOffset, DomEnd);
            }

            return DomStart + (int)Math.Round(charOffset * (DomEnd - DomStart) / (double)length);
        }

        public int CharOffset(int domOffset)
        {
            var length = Fragment.Text.Length;
            var span = DomEnd - DomStart;
            if (span == 0)
            {
                return 0;
            }

            if (length == span)
            {
                return Math.Clamp(domOffset - DomStart, 0, length);
            }

            return (int)Math.Round((domOffset - DomStart) * length / (double)span);
        }
    }
}
