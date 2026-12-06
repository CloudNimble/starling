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
    private readonly List<(Element Block, BoxHitTester.PlacedFragment Rect)> _emptyBlocks = [];
    private readonly Dictionary<Text, (int First, int Last)> _byText = new(ReferenceEqualityComparer.Instance);

    public CaretGeometry(BlockBox root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var cursors = new Dictionary<Text, int>(ReferenceEqualityComparer.Instance);
        Collect(root, 0, 0, cursors);
    }

    public CaretRect? GetCaretRect(DomPoint point)
    {
        if (point.Node is Text text && _byText.TryGetValue(text, out var range))
        {
            for (var i = range.First; i <= range.Last; i++)
            {
                var placed = _fragments[i];
                if (point.Offset < placed.DomEnd || (point.Offset == placed.DomEnd && (i == range.Last || _fragments[i + 1].DomStart > point.Offset)))
                {
                    var offset = placed.CharOffset(Math.Max(point.Offset, placed.DomStart));
                    var fragment = placed.Fragment;
                    return new CaretRect(fragment.X + SelectionModel.XAt(fragment, offset), fragment.Y, fragment.Height);
                }
            }

            var last = _fragments[range.Last].Fragment;
            return new CaretRect(last.X + last.Width, last.Y, last.Height);
        }

        var children = point.Node.ChildNodes.ToList();
        if (point.Offset > 0 && point.Offset <= children.Count && children[point.Offset - 1] is Text before
            && GetCaretRect(new DomPoint(before, before.Length)) is { } after)
        {
            return after;
        }

        if (point.Offset < children.Count && children[point.Offset] is Text next
            && GetCaretRect(new DomPoint(next, 0)) is { } ahead)
        {
            return ahead;
        }

        for (Node? node = point.Node; node is not null; node = node.ParentNode)
        {
            foreach (var (block, rect) in _emptyBlocks)
            {
                if (ReferenceEquals(block, node))
                {
                    return new CaretRect(rect.X, rect.Y, rect.Height);
                }
            }
        }

        return null;
    }

    public DomPoint? GetPositionFromPoint(Element root, double x, double y)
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

        foreach (var (block, rect) in _emptyBlocks)
        {
            if (root.Contains(block))
            {
                candidates.Add(rect);
                targets.Add(block);
            }
        }

        var caret = SelectionModel.CaretFromPoint(candidates, x, y);
        if (!caret.IsValid)
        {
            return null;
        }

        return targets[caret.FragmentIndex] switch
        {
            Placed placed => new DomPoint(placed.Text, placed.DomOffset(caret.CharOffset)),
            Element block => new DomPoint(block, 0),
            _ => null,
        };
    }

    private void Collect(Box box, double originX, double originY, Dictionary<Text, int> cursors)
    {
        var frameX = originX + box.Frame.X;
        var frameY = originY + box.Frame.Y;
        if (box is TextBox { TextNode: { } text } textBox)
        {
            var cursor = cursors.GetValueOrDefault(text);
            foreach (var fragment in textBox.Fragments)
            {
                var (start, end) = Align(text.Data, fragment.Text, ref cursor);
                var placed = new BoxHitTester.PlacedFragment(frameX + fragment.X, frameY + fragment.Y, fragment.Width, fragment.Height,
                    fragment.Text, fragment.Shaped);
                _fragments.Add(new Placed(text, start, end, placed));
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
            _emptyBlocks.Add((element, new BoxHitTester.PlacedFragment(contentX, contentY, 0, Math.Max(height, 1), string.Empty)));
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

    private sealed record Placed(Text Text, int DomStart, int DomEnd, BoxHitTester.PlacedFragment Fragment)
    {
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
