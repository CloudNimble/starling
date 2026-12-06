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

    // Null when every fragment was collected up front; otherwise the boxes that text nodes and
    // elements are looked up in, and the text nodes found to have no fragments.
    private readonly BoxLookup? _lookup;
    private readonly HashSet<Text> _unplaced = new(ReferenceEqualityComparer.Instance);

    /// <summary>Collects every text fragment of the tree under <paramref name="root"/>.</summary>
    public CaretGeometry(BlockBox root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
        var cursors = new Dictionary<Text, int>(ReferenceEqualityComparer.Instance);
        Collect(root, 0, 0, cursors);
    }

    /// <summary>Places the fragments of a text node only when a caret or a selection asks for it,
    /// from the boxes <paramref name="lookup"/> holds for text nodes and elements. A box that is not
    /// in the tree under <paramref name="root"/> is not rendered.</summary>
    public CaretGeometry(BlockBox root, BoxLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(lookup);
        _root = root;
        _lookup = lookup;
    }

    /// <summary>Caret geometry for <paramref name="page"/>, placed on demand when its layout session can
    /// find boxes, otherwise collected from the whole tree.</summary>
    internal static CaretGeometry Of(LaidOutPage page)
        => BoxLookup.Of(page) is { } lookup ? new CaretGeometry(page.Root, lookup) : new CaretGeometry(page.Root);

    /// <summary>The boxes of a laid-out tree: the run of a text node and the box of an element, each
    /// null when it is not in the tree.</summary>
    internal sealed record BoxLookup(Func<Text, TextBox?> TextBox, Func<Element, Box?> ElementBox)
    {
        /// <summary>The boxes of the page's retained tree, or null without a layout session that holds it.</summary>
        public static BoxLookup? Of(LaidOutPage page)
        {
            if (page.LayoutSessionIfAny is not { } session || !ReferenceEquals(session.Root, page.Root))
            {
                return null;
            }

            var root = page.Root;
            return new BoxLookup(
                text => session.BoxOf(text) is { } run && IsUnder(root, run) ? run : null,
                element => session.BoxOf(element) is { } box && IsUnder(root, box) ? box : null);
        }

        private static bool IsUnder(BlockBox root, Box box)
        {
            var current = box;
            while (current.Parent is { } parent)
            {
                current = parent;
            }

            return ReferenceEquals(current, root);
        }
    }

    /// <summary>The fragments of <paramref name="text"/> in line order, each matched to its DOM offsets.</summary>
    internal IEnumerable<Placed> FragmentsOf(Text text)
    {
        if (!TryPlace(text, out var range))
        {
            yield break;
        }

        for (var i = range.First; i <= range.Last; i++)
        {
            yield return _fragments[i];
        }
    }

    private bool TryPlace(Text text, out (int First, int Last) range)
    {
        if (_byText.TryGetValue(text, out range))
        {
            return true;
        }

        if (_lookup is null || _unplaced.Contains(text) || _lookup.TextBox(text) is not { } run || run.Fragments.Count == 0
            || BorderBoxOrigin(run) is not var (frameX, frameY))
        {
            _unplaced.Add(text);
            return false;
        }

        var cursor = 0;
        AddFragments(text, run, frameX, frameY, ref cursor);
        return _byText.TryGetValue(text, out range);
    }

    // The document position of a box's border box, as Collect accumulates it, or null when the box
    // is not in the tree under the root.
    private (double X, double Y)? BorderBoxOrigin(Box box)
    {
        var x = box.Frame.X;
        var y = box.Frame.Y;
        var current = box;
        while (current.Parent is { } parent)
        {
            x += parent.Frame.X + parent.Border.Left + parent.Padding.Left;
            y += parent.Frame.Y + parent.Border.Top + parent.Padding.Top;
            current = parent;
        }

        return ReferenceEquals(current, _root) ? (x, y) : null;
    }

    public CaretRect? GetCaretRect(DomPoint point, CaretAffinity affinity) => Locate(point, affinity)?.Rect;

    /// <summary>The caret at <paramref name="point"/> with the box it is drawn in: the text run
    /// that holds it, or the block of an empty line.</summary>
    internal LocatedCaret? Locate(DomPoint point, CaretAffinity affinity)
    {
        if (point.Node is Text text && TryPlace(text, out var range))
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
            if (EmptyLineOf(node) is { } line)
            {
                var rect = line.Rect;
                return new LocatedCaret(line.Box, line.OriginX, line.OriginY, new CaretRect(rect.X, rect.Y, rect.Height));
            }
        }

        return null;
    }

    private EmptyLine? EmptyLineOf(Node node)
    {
        if (_lookup is null)
        {
            foreach (var line in _emptyBlocks)
            {
                if (ReferenceEquals(line.Block, node))
                {
                    return line;
                }
            }

            return null;
        }

        if (node is not Element element || _lookup.ElementBox(element) is not BlockBox box || BorderBoxOrigin(box) is not var (frameX, frameY))
        {
            return null;
        }

        return EmptyLineAt(box, element, frameX, frameY);
    }

    // An empty line, such as a block holding only a placeholder br, has no fragments but still takes a caret.
    private static EmptyLine? EmptyLineAt(Box box, Element element, double frameX, double frameY)
    {
        if (box is not BlockBox || box.Frame.Height <= 0 || HasBlockChild(box) || HasPlacedText(box))
        {
            return null;
        }

        var contentX = frameX + box.Border.Left + box.Padding.Left;
        var contentY = frameY + box.Border.Top + box.Padding.Top;
        var height = box.Frame.Height - box.Border.Vertical - box.Padding.Vertical;
        return new EmptyLine(element, new BoxHitTester.PlacedFragment(contentX, contentY, 0, Math.Max(height, 1), string.Empty),
            box, frameX, frameY);
    }

    private static bool HasPlacedText(Box box)
    {
        if (box is TextBox { TextNode: not null } text)
        {
            return text.Fragments.Count > 0;
        }

        foreach (var child in box.Children)
        {
            if (HasPlacedText(child))
            {
                return true;
            }
        }

        return false;
    }

    public TextControlView? GetTextControlView(Element control)
        => TextControlGeometry.Find(_root, control, scroll: null) is { } geometry
            ? new TextControlView(geometry.Lines, geometry.VisibleHeight)
            : null;

    public CaretPosition? GetPositionFromPoint(Element root, double x, double y)
    {
        if (_lookup is not null)
        {
            return PositionFromPlaced(root, x, y);
        }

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

        return Pick(candidates, targets, x, y);
    }

    private CaretPosition? Pick(List<BoxHitTester.PlacedFragment> candidates, List<object> targets, double x, double y)
    {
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
            AddFragments(text, textBox, frameX, frameY, ref cursor);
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

        if (_fragments.Count == before && box.Element is { } element && EmptyLineAt(box, element, frameX, frameY) is { } line)
        {
            _emptyBlocks.Add(line);
        }
    }

    private void AddFragments(Text text, TextBox textBox, double frameX, double frameY, ref int cursor)
    {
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
    }

    // GetPositionFromPoint over the text nodes and empty lines under root, placed on demand.
    private CaretPosition? PositionFromPlaced(Element root, double x, double y)
    {
        var candidates = new List<BoxHitTester.PlacedFragment>();
        var targets = new List<object>();
        foreach (var node in root.Descendants())
        {
            if (node is Text text)
            {
                foreach (var placed in FragmentsOf(text))
                {
                    candidates.Add(placed.Fragment);
                    targets.Add(placed);
                }
            }
        }

        if (EmptyLineOf(root) is { } own)
        {
            candidates.Add(own.Rect);
            targets.Add(own.Block);
        }

        foreach (var node in root.Descendants())
        {
            if (node is Element element && EmptyLineOf(element) is { } line)
            {
                candidates.Add(line.Rect);
                targets.Add(line.Block);
            }
        }

        return Pick(candidates, targets, x, y);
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

    /// <summary>The DOM offsets of <paramref name="data"/> that the next fragment of its run shows, matching
    /// the fragment's text from <paramref name="cursor"/> on, which it advances past them. A collapsed space
    /// fragment stands for the whole white-space run it replaced, and collapsed white space before a word was
    /// dropped by layout.</summary>
    internal static (int Start, int End) Align(string data, string fragment, ref int cursor)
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

        public int CharOffset(int domOffset) => FragmentOffset(DomStart, DomEnd, Fragment.Text.Length, domOffset);
    }

    /// <summary>The offset in a fragment of <paramref name="length"/> characters that shows DOM offsets
    /// [<paramref name="domStart"/>, <paramref name="domEnd"/>) for <paramref name="domOffset"/>. Text
    /// transforms can change the length; offsets then scale across the fragment.</summary>
    internal static int FragmentOffset(int domStart, int domEnd, int length, int domOffset)
    {
        var span = domEnd - domStart;
        if (span == 0)
        {
            return 0;
        }

        if (length == span)
        {
            return Math.Clamp(domOffset - domStart, 0, length);
        }

        return Math.Clamp((int)Math.Round((domOffset - domStart) * length / (double)span), 0, length);
    }
}
