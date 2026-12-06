// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>The default DOM changes of editing operations inside one editing host, following
/// the behaviour Chrome and Firefox share and the execCommand draft where they differ.</summary>
internal sealed class EditOperations(Element host, EditTransaction transaction)
{
    private const char NoBreakSpace = ' ';

    private readonly Document _document = host.OwnerDocument!;

    public Element Host { get; } = host;

    private bool PlaintextOnly => EditingHost.IsPlaintextOnly(Host);

    // ---- Insertion --------------------------------------------------------------

    /// <summary>Inserts <paramref name="text"/> at <paramref name="point"/> and returns the point
    /// after it. Line feeds split paragraphs, except in a plaintext-only host.</summary>
    public DomPoint InsertText(DomPoint point, string text, IReadOnlyList<(InlineFormat Format, bool On)> typingStyle)
    {
        if (!PlaintextOnly && text.AsSpan().IndexOfAny('\n', '\r') >= 0)
        {
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    point = InsertParagraph(point);
                }

                point = InsertText(point, lines[i], typingStyle);
            }

            return point;
        }

        if (text.Length == 0)
        {
            return point;
        }

        Text node;
        int offset;
        if (typingStyle.Count > 0)
        {
            (node, offset) = InsertStyledText(point, text, typingStyle);
        }
        else if (point.Node is Text pointText)
        {
            node = pointText;
            offset = point.Offset;
            transaction.InsertText(node, offset, text);
        }
        else
        {
            var previous = ChildAt(point.Node, point.Offset - 1);
            var next = ChildAt(point.Node, point.Offset);
            if (previous is Text previousText)
            {
                node = previousText;
                offset = previousText.Length;
            }
            else if (next is Text nextText)
            {
                node = nextText;
                offset = 0;
            }
            else
            {
                node = _document.CreateTextNode(string.Empty);
                offset = 0;
                transaction.Insert(point.Node, node, next);
            }

            transaction.InsertText(node, offset, text);
        }

        var after = new DomPoint(node, offset + text.Length);
        RemovePlaceholderAfter(node);
        NormalizeSpaces(node, offset);
        NormalizeSpaces(node, after.Offset);
        return after;
    }

    private (Text Node, int Offset) InsertStyledText(DomPoint point, string text, IReadOnlyList<(InlineFormat Format, bool On)> typingStyle)
    {
        var node = _document.CreateTextNode(text);
        Node outer = node;
        foreach (var (format, on) in typingStyle)
        {
            if (on)
            {
                var wrapper = _document.CreateElement(InlineFormats.TagName(format));
                wrapper.AppendChild(outer);
                outer = wrapper;
            }
        }

        var (parent, index) = SplitTextAt(point);
        transaction.Insert(parent, outer, ChildAt(parent, index));
        foreach (var (format, on) in typingStyle)
        {
            if (!on)
            {
                RemoveFormat(node, format);
            }
        }

        return (node, 0);
    }

    /// <summary>Inserts the children of <paramref name="fragment"/> at <paramref name="point"/>
    /// and returns the point after the last one.</summary>
    public DomPoint InsertFragment(DomPoint point, DocumentFragment fragment)
    {
        var nodes = new List<Node>();
        for (var child = fragment.FirstChild; child is not null; child = child.NextSibling)
        {
            nodes.Add(child);
        }

        if (nodes.Count == 0)
        {
            return point;
        }

        var (parent, index) = SplitTextAt(point);
        var before = ChildAt(parent, index);
        foreach (var node in nodes)
        {
            transaction.Insert(parent, node, before);
        }

        var last = nodes[^1];
        RemovePlaceholderAfter(last);
        return last is Text text ? new DomPoint(text, text.Length) : DomPoint.After(last);
    }

    /// <summary>Splits the block at <paramref name="point"/> and returns the first caret point of
    /// the new block. A plaintext-only host gets a line feed instead.</summary>
    public DomPoint InsertParagraph(DomPoint point)
    {
        if (PlaintextOnly)
        {
            return InsertText(point, "\n", []);
        }

        var block = BlockOf(point.Node);
        if (ReferenceEquals(block, Host))
        {
            (block, point) = WrapParagraph(point);
        }

        if (block.LocalName == "li" && !HasVisibleContent(block))
        {
            return OutdentEmptyListItem(block);
        }

        var atEnd = !HasVisibleContentAfter(point, block);
        var name = block.LocalName switch
        {
            _ when atEnd && EditingElements.IsHeading(block) => "div",
            "dt" => "dd",
            "dd" => "dt",
            _ => block.LocalName,
        };
        var created = _document.CreateElement(name);
        if (name == block.LocalName)
        {
            CopyAttributes(block, created);
        }

        var (_, index) = SplitAncestors(point, block);
        while (ChildAt(block, index) is { } moved)
        {
            transaction.Insert(created, moved, null);
        }

        transaction.Insert(block.ParentNode!, created, block.NextSibling);
        EnsurePlaceholder(block);
        EnsurePlaceholder(created);
        NormalizeBlockEdges(block);
        NormalizeBlockEdges(created);
        return FirstPointIn(created);
    }

    /// <summary>Inserts a <c>br</c> at <paramref name="point"/> and returns the point after it.
    /// A plaintext-only host gets a line feed instead.</summary>
    public DomPoint InsertLineBreak(DomPoint point)
    {
        if (PlaintextOnly)
        {
            return InsertText(point, "\n", []);
        }

        var br = _document.CreateElement("br");
        var (parent, index) = SplitTextAt(point);
        transaction.Insert(parent, br, ChildAt(parent, index));
        if (!HasVisibleContentAfter(DomPoint.After(br), BlockOf(br)))
        {
            transaction.Insert(parent, _document.CreateElement("br"), br.NextSibling);
        }

        if (br.PreviousSibling is Text previous)
        {
            NormalizeSpaces(previous, previous.Length);
        }

        return DomPoint.After(br);
    }

    // ---- Deletion ---------------------------------------------------------------

    /// <summary>Deletes everything between two points of the host, merges the blocks the
    /// deletion joined, and returns the collapsed point that remains.</summary>
    public DomPoint DeleteRange(DomPoint start, DomPoint end)
    {
        if (DomPoint.Compare(start, end) >= 0)
        {
            return start;
        }

        var startBlock = BlockOf(start.Node);
        var endBlock = BlockOf(end.Node);
        if (ReferenceEquals(start.Node, end.Node) && start.Node is CharacterData data)
        {
            transaction.DeleteText(data, start.Offset, end.Offset - start.Offset);
        }
        else
        {
            var contained = ContainedNodes(start, end);
            if (start.Node is CharacterData first && start.Offset < first.Length)
            {
                transaction.DeleteText(first, start.Offset, first.Length - start.Offset);
            }

            if (end.Node is CharacterData last && end.Offset > 0)
            {
                transaction.DeleteText(last, 0, end.Offset);
            }

            foreach (var node in contained)
            {
                transaction.Remove(node);
            }
        }

        if (!ReferenceEquals(startBlock, endBlock) && endBlock.IsConnectedToDocument && Host.Contains(endBlock))
        {
            MergeBlocks(startBlock, endBlock);
        }

        return Cleanup(start);
    }

    /// <summary>Removes one caret unit before or after a collapsed point and returns the point
    /// that remains. A block boundary merges the two blocks.</summary>
    public DomPoint DeleteUnit(CaretMap map, CaretMap.Stop stop, EditDirection direction, out bool changed)
    {
        var other = direction == EditDirection.Backward ? map.Previous(stop, out var unit) : map.Next(stop, out unit);
        changed = other is not null;
        if (other is null)
        {
            return map.Point(stop);
        }

        switch (unit.Kind)
        {
            case CaretMap.UnitKind.Text:
                {
                    var text = (Text)unit.Node;
                    var (start, end) = ExtendOverCollapsedSpace(text, unit.Start, unit.End);
                    transaction.DeleteText(text, start, end - start);
                    return Cleanup(new DomPoint(text, start));
                }
            case CaretMap.UnitKind.Atom or CaretMap.UnitKind.Break:
                {
                    var before = DomPoint.Before(unit.Node);
                    transaction.Remove(unit.Node);
                    return Cleanup(before);
                }
            default:
                {
                    var (from, to) = Ordered(map.Point(stop), map.Point(other.Value));
                    return DeleteRange(from, to);
                }
        }
    }

    /// <summary>The range one unit or word before or after a collapsed point, as
    /// <c>getTargetRanges()</c> reports it, or null at the edge of the host.</summary>
    public static (DomPoint Start, DomPoint End)? DeletionRange(CaretMap map, CaretMap.Stop stop, EditDirection direction, DeletionUnit unit)
    {
        CaretMap.Stop? other = unit == DeletionUnit.Word
            ? map.WordBoundary(stop, direction == EditDirection.Forward)
            : direction == EditDirection.Backward ? map.Previous(stop, out _) : map.Next(stop, out _);
        if (other is not { } target || target == stop)
        {
            return null;
        }

        return Ordered(map.Point(stop), map.Point(target));
    }

    private static (DomPoint, DomPoint) Ordered(DomPoint a, DomPoint b) => DomPoint.Compare(a, b) <= 0 ? (a, b) : (b, a);

    // A deleted collapsible space takes the invisible spaces beside it, or the space would
    // still render.
    private static (int Start, int End) ExtendOverCollapsedSpace(Text text, int start, int end)
    {
        var data = text.Data;
        if (EditingElements.PreservesWhiteSpace(text.ParentElement!) || end - start != 1 || !IsCollapsible(data[start]))
        {
            return (start, end);
        }

        while (start > 0 && IsCollapsible(data[start - 1]))
        {
            start--;
        }

        while (end < data.Length && IsCollapsible(data[end]))
        {
            end++;
        }

        return (start, end);
    }

    // The topmost nodes wholly inside [start, end], in tree order.
    private List<Node> ContainedNodes(DomPoint start, DomPoint end)
    {
        var nodes = new List<Node>();
        Node? node = start.Node is CharacterData || ChildAt(start.Node, start.Offset) is null
            ? NextSkippingChildren(start.Node)
            : ChildAt(start.Node, start.Offset);
        while (node is not null && Host.Contains(node) && DomPoint.Compare(DomPoint.Before(node), end) < 0)
        {
            if (node.Contains(end.Node))
            {
                node = node.FirstChild ?? NextSkippingChildren(node);
                continue;
            }

            if (DomPoint.Compare(DomPoint.After(node), end) <= 0)
            {
                nodes.Add(node);
                node = NextSkippingChildren(node);
                continue;
            }

            break;
        }

        return nodes;
    }

    private Node? NextSkippingChildren(Node node)
    {
        for (var current = node; current is not null && !ReferenceEquals(current, Host); current = current.ParentNode)
        {
            if (current.NextSibling is { } next)
            {
                return next;
            }
        }

        return null;
    }

    // Moves the first line of the later block to the end of the earlier one and removes the
    // later block when nothing remains in it.
    private void MergeBlocks(Element startBlock, Element endBlock)
    {
        Node destinationParent;
        Node? destinationBefore;
        Node? first;
        if (startBlock.Contains(endBlock))
        {
            var top = ChildOf(startBlock, endBlock);
            destinationParent = startBlock;
            destinationBefore = top;
            first = endBlock.FirstChild;
        }
        else if (endBlock.Contains(startBlock))
        {
            destinationParent = startBlock;
            destinationBefore = null;
            first = ChildOf(endBlock, startBlock).NextSibling;
        }
        else
        {
            destinationParent = startBlock;
            destinationBefore = null;
            first = endBlock.FirstChild;
        }

        RemoveTrailingPlaceholder(startBlock);
        for (var node = first; node is not null;)
        {
            if (node is Element element && EditingElements.IsBlock(element))
            {
                break;
            }

            var next = node.NextSibling;
            if (node is Element { LocalName: "br" })
            {
                transaction.Remove(node);
                break;
            }

            transaction.Insert(destinationParent, node, destinationBefore);
            node = next;
        }

        for (Node? empty = endBlock; empty is Element element && !ReferenceEquals(element, Host) && !element.Contains(startBlock)
            && !HasVisibleContent(element); )
        {
            var parent = element.ParentNode;
            transaction.Remove(element);
            empty = parent;
        }
    }

    private static Node ChildOf(Node ancestor, Node descendant)
    {
        var node = descendant;
        while (!ReferenceEquals(node.ParentNode, ancestor))
        {
            node = node.ParentNode!;
        }

        return node;
    }

    // After a deletion: drop an emptied text node and the empty inline elements around it, give
    // an emptied block its placeholder and keep the spaces at the caret rendered.
    private DomPoint Cleanup(DomPoint point)
    {
        if (point.Node is Text text && text.Length == 0 && text.ParentNode is { } parent)
        {
            point = DomPoint.Before(text);
            transaction.Remove(text);
            for (var node = parent; node is Element element && !ReferenceEquals(element, Host)
                && !EditingElements.IsBlock(element) && element.FirstChild is null; node = point.Node)
            {
                point = DomPoint.Before(element);
                transaction.Remove(element);
            }
        }

        var block = BlockOf(point.Node);
        if (!ReferenceEquals(block, Host))
        {
            EnsurePlaceholder(block);
        }

        if (point.Node is Text remaining)
        {
            NormalizeSpaces(remaining, point.Offset);
        }
        else
        {
            if (ChildAt(point.Node, point.Offset - 1) is Text before)
            {
                NormalizeSpaces(before, before.Length);
            }

            if (ChildAt(point.Node, point.Offset) is Text after)
            {
                NormalizeSpaces(after, 0);
            }
        }

        return point;
    }

    // ---- Formatting -------------------------------------------------------------

    /// <summary>Applies <paramref name="format"/> to the visible text between two points, or
    /// removes it when all of that text has it. Returns the points around the formatted text.</summary>
    public (DomPoint Start, DomPoint End) ToggleFormat(DomPoint start, DomPoint end, InlineFormat format)
    {
        (start, end) = SplitTextBoundaries(start, end);
        var texts = TextsBetween(start, end);
        if (texts.Count == 0)
        {
            return (start, end);
        }

        var apply = !texts.TrueForAll(text => InlineFormats.Has(text, format, Host));
        foreach (var text in texts)
        {
            if (apply)
            {
                if (!InlineFormats.Has(text, format, Host))
                {
                    Wrap(text, format);
                }
            }
            else
            {
                RemoveFormat(text, format);
            }
        }

        return (new DomPoint(texts[0], 0), new DomPoint(texts[^1], texts[^1].Length));
    }

    /// <summary>True when every visible text between the points has <paramref name="format"/>;
    /// null when only some of it has.</summary>
    public static bool? FormatState(Element host, DomPoint start, DomPoint end, InlineFormat format)
    {
        var texts = VisibleTexts(host, start, end);
        if (texts.Count == 0)
        {
            return start.Node is Text text ? InlineFormats.Has(text, format, host)
                : start.Node is Element element && InlineFormats.HasElement(element, format, host);
        }

        var count = texts.Count(text => InlineFormats.Has(text, format, host));
        return count == texts.Count ? true : count == 0 ? false : null;
    }

    private (DomPoint Start, DomPoint End) SplitTextBoundaries(DomPoint start, DomPoint end)
    {
        if (end.Node is Text endText && end.Offset > 0 && end.Offset < endText.Length)
        {
            transaction.SplitText(endText, end.Offset);
            end = new DomPoint(endText, endText.Length);
        }

        if (start.Node is Text startText && start.Offset > 0 && start.Offset < startText.Length)
        {
            var created = transaction.SplitText(startText, start.Offset);
            if (ReferenceEquals(end.Node, startText))
            {
                end = new DomPoint(created, end.Offset - start.Offset);
            }

            start = new DomPoint(created, 0);
        }

        return (start, end);
    }

    private List<Text> TextsBetween(DomPoint start, DomPoint end) => VisibleTexts(Host, start, end);

    private static List<Text> VisibleTexts(Element host, DomPoint start, DomPoint end)
    {
        var texts = new List<Text>();
        var map = CaretMap.For(host);
        var current = map.Locate(start);
        var last = map.Locate(end);
        while (current != last && map.Next(current, out var unit) is { } next)
        {
            if (unit.Kind == CaretMap.UnitKind.Text && unit.Node is Text text && (texts.Count == 0 || !ReferenceEquals(texts[^1], text)))
            {
                texts.Add(text);
            }

            current = next;
        }

        return texts;
    }

    private void Wrap(Text text, InlineFormat format)
    {
        var tag = InlineFormats.TagName(format);
        if (text.PreviousSibling is Element { LocalName: var name } previous && name == tag && previous.Attributes.Count == 0)
        {
            transaction.Insert(previous, text, null);
            return;
        }

        var wrapper = _document.CreateElement(tag);
        transaction.Insert(text.ParentNode!, wrapper, text);
        transaction.Insert(wrapper, text, null);
    }

    private void RemoveFormat(Text text, InlineFormat format)
    {
        while (InlineFormats.FormattingAncestor(text, format, Host) is { } ancestor)
        {
            var limit = ancestor.ParentNode!;
            SplitAncestorsUpTo(DomPoint.After(text), limit);
            SplitAncestorsUpTo(DomPoint.Before(text), limit);
            var isolated = InlineFormats.FormattingAncestor(text, format, Host)!;
            while (isolated.FirstChild is { } child)
            {
                transaction.Insert(isolated.ParentNode!, child, isolated);
            }

            transaction.Remove(isolated);
        }
    }

    // ---- Structure helpers ------------------------------------------------------

    /// <summary>The innermost block element that holds <paramref name="node"/>, or the host.</summary>
    public Element BlockOf(Node node)
    {
        for (Node? current = node; current is not null; current = current.ParentNode)
        {
            if (ReferenceEquals(current, Host))
            {
                return Host;
            }

            if (current is Element element && EditingElements.IsBlock(element))
            {
                return element;
            }
        }

        return Host;
    }

    private static Node? ChildAt(Node parent, int index)
    {
        if (index < 0)
        {
            return null;
        }

        var child = parent.FirstChild;
        for (var i = 0; child is not null && i < index; i++)
        {
            child = child.NextSibling;
        }

        return child;
    }

    // Turns a point inside a text node into a point between nodes, splitting the text.
    private (Node Parent, int Index) SplitTextAt(DomPoint point)
    {
        if (point.Node is not Text text)
        {
            return (point.Node, point.Offset);
        }

        if (point.Offset <= 0)
        {
            var before = DomPoint.Before(text);
            return (before.Node, before.Offset);
        }

        if (point.Offset < text.Length)
        {
            transaction.SplitText(text, point.Offset);
        }

        var after = DomPoint.After(text);
        return (after.Node, after.Offset);
    }

    // Splits each inline ancestor of the point up to the block and returns the point as an
    // index into the block.
    private (Node Parent, int Index) SplitAncestors(DomPoint point, Element block) => SplitAncestorsUpTo(point, block);

    private (Node Parent, int Index) SplitAncestorsUpTo(DomPoint point, Node limit)
    {
        var (parent, index) = SplitTextAt(point);
        while (!ReferenceEquals(parent, limit))
        {
            var element = (Element)parent;
            var count = element.ChildNodes.Count();
            DomPoint next;
            if (index <= 0)
            {
                next = DomPoint.Before(element);
            }
            else if (index >= count)
            {
                next = DomPoint.After(element);
            }
            else
            {
                var clone = _document.CreateElement(element.LocalName);
                CopyAttributes(element, clone);
                while (ChildAt(element, index) is { } moved)
                {
                    transaction.Insert(clone, moved, null);
                }

                transaction.Insert(element.ParentNode!, clone, element.NextSibling);
                next = DomPoint.After(element);
            }

            (parent, index) = (next.Node, next.Offset);
        }

        return (parent, index);
    }

    // execCommand draft "insertParagraph": inline content directly in the host is first
    // wrapped in a div, bounded by blocks and line breaks.
    private (Element Block, DomPoint Point) WrapParagraph(DomPoint point)
    {
        Node? anchor;
        if (point.Node is Element element && ReferenceEquals(element, Host))
        {
            anchor = ChildAt(Host, point.Offset - 1) is { } previous && !IsBoundary(previous) ? previous : ChildAt(Host, point.Offset);
        }
        else
        {
            anchor = ChildOf(Host, point.Node);
        }

        var wrapper = _document.CreateElement("div");
        if (anchor is null || IsBoundary(anchor) && anchor is not Element { LocalName: "br" })
        {
            transaction.Insert(Host, wrapper, anchor);
            return (wrapper, new DomPoint(wrapper, 0));
        }

        var first = anchor;
        while (first.PreviousSibling is { } previousSibling && !IsBoundary(previousSibling))
        {
            first = previousSibling;
        }

        var last = anchor;
        while (last is not Element { LocalName: "br" } && last.NextSibling is { } nextSibling
            && !(nextSibling is Element block && EditingElements.IsBlock(block)))
        {
            last = nextSibling;
        }

        var hostIndex = point.Node == Host ? point.Offset - DomRange.IndexOf(first) : -1;
        transaction.Insert(Host, wrapper, first);
        var stop = last.NextSibling;
        for (var node = first; node is not null && !ReferenceEquals(node, stop);)
        {
            var next = node.NextSibling;
            transaction.Insert(wrapper, node, null);
            node = next;
        }

        return (wrapper, hostIndex >= 0 ? new DomPoint(wrapper, hostIndex) : point);
    }

    private static bool IsBoundary(Node node) => node is Element element
        && (EditingElements.IsBlock(element) || element.LocalName == "br");

    // Enter in an empty list item ends the list there and continues in a div after it.
    private DomPoint OutdentEmptyListItem(Element item)
    {
        var list = item.ParentNode as Element;
        var paragraph = _document.CreateElement("div");
        paragraph.AppendChild(_document.CreateElement("br"));
        if (list is null || list.LocalName is not ("ul" or "ol") || ReferenceEquals(list, Host))
        {
            transaction.Insert(item.ParentNode!, paragraph, item);
            transaction.Remove(item);
            return new DomPoint(paragraph, 0);
        }

        if (item.NextSibling is not null)
        {
            var rest = _document.CreateElement(list.LocalName);
            CopyAttributes(list, rest);
            while (item.NextSibling is { } moved)
            {
                transaction.Insert(rest, moved, null);
            }

            transaction.Insert(list.ParentNode!, rest, list.NextSibling);
        }

        transaction.Remove(item);
        transaction.Insert(list.ParentNode!, paragraph, list.NextSibling);
        if (list.FirstChild is null)
        {
            transaction.Remove(list);
        }

        return new DomPoint(paragraph, 0);
    }

    private DomPoint FirstPointIn(Element block)
    {
        Node node = block;
        while (node.FirstChild is { } child && child is not Element { LocalName: "br" })
        {
            if (child is Text text)
            {
                return new DomPoint(text, 0);
            }

            node = child;
        }

        return new DomPoint(node, 0);
    }

    private static void CopyAttributes(Element from, Element to)
    {
        foreach (var attribute in from.Attributes)
        {
            if (attribute.LocalName != "id")
            {
                to.SetAttribute(attribute.Name, attribute.Value);
            }
        }
    }

    // ---- Placeholders and white space ---------------------------------------------

    private void EnsurePlaceholder(Element block)
    {
        if (!HasVisibleContent(block))
        {
            if (block.LastChild is Element { LocalName: "br" })
            {
                return;
            }

            transaction.Insert(block, _document.CreateElement("br"), null);
        }
    }

    private void RemoveTrailingPlaceholder(Element block)
    {
        var last = block.LastChild;
        while (last is Text { Data: var data } && IsAllCollapsible(data))
        {
            last = last.PreviousSibling;
        }

        if (last is Element { LocalName: "br" } br)
        {
            transaction.Remove(br);
        }
    }

    // A br that no longer ends an empty line is removed once text is inserted before it.
    private void RemovePlaceholderAfter(Node inserted)
    {
        var block = BlockOf(inserted);
        var next = NextInBlock(inserted, block);
        while (next is Text { Data: var data } && IsAllCollapsible(data))
        {
            next = NextInBlock(next, block);
        }

        if (next is Element { LocalName: "br" } br && !HasVisibleContentAfter(DomPoint.After(br), block))
        {
            transaction.Remove(br);
        }
    }

    private static Node? NextInBlock(Node node, Element block)
    {
        for (var current = node; current is not null && !ReferenceEquals(current, block); current = current.ParentNode)
        {
            if (current.NextSibling is { } next)
            {
                return next is Element element && EditingElements.IsBlock(element) ? null : next;
            }
        }

        return null;
    }

    private static bool HasVisibleContent(Element element)
    {
        for (var child = element.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child)
            {
                case Text text when !IsAllCollapsible(text.Data) || EditingElements.PreservesWhiteSpace(element) && text.Length > 0:
                    return true;
                case Element { LocalName: "br" }:
                    return true;
                case Element nested when EditingElements.IsAtomic(nested):
                    return true;
                case Element nested when EditingElements.IsRendered(nested) && HasVisibleContent(nested):
                    return true;
            }
        }

        return false;
    }

    // True when rendered content other than a trailing br follows the point inside the block.
    private static bool HasVisibleContentAfter(DomPoint point, Element block)
    {
        Node? node;
        if (point.Node is Text text)
        {
            if (!IsAllCollapsible(text.Data.AsSpan(point.Offset)))
            {
                return true;
            }

            node = NextInBlock(text, block);
        }
        else
        {
            node = ChildAt(point.Node, point.Offset) ?? NextInBlock(point.Node, block);
        }

        for (; node is not null; node = NextInBlock(node, block))
        {
            switch (node)
            {
                case Text t when !IsAllCollapsible(t.Data):
                    return true;
                case Element { LocalName: "br" } br:
                    if (NextInBlock(br, block) is { } after && HasVisibleContentFrom(after, block))
                    {
                        return true;
                    }

                    return false;
                case Element element when EditingElements.IsAtomic(element):
                    return true;
                case Element element when EditingElements.IsRendered(element) && HasVisibleContent(element):
                    return true;
            }
        }

        return false;
    }

    private static bool HasVisibleContentFrom(Node node, Element block)
    {
        for (Node? current = node; current is not null; current = NextInBlock(current, block))
        {
            switch (current)
            {
                case Text t when !IsAllCollapsible(t.Data):
                case Element { LocalName: "br" }:
                    return true;
                case Element element when EditingElements.IsAtomic(element):
                    return true;
                case Element element when EditingElements.IsRendered(element) && HasVisibleContent(element):
                    return true;
            }
        }

        return false;
    }

    private void NormalizeBlockEdges(Element block)
    {
        if (FirstText(block) is { } first)
        {
            NormalizeSpaces(first, 0);
        }

        if (LastText(block) is { } last)
        {
            NormalizeSpaces(last, last.Length);
        }
    }

    private static Text? FirstText(Node node)
    {
        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Text text)
            {
                return text;
            }

            if (child is Element element && !EditingElements.IsBlock(element) && FirstText(element) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static Text? LastText(Node node)
    {
        for (var child = node.LastChild; child is not null; child = child.PreviousSibling)
        {
            if (child is Text text)
            {
                return text;
            }

            if (child is Element element && !EditingElements.IsBlock(element) && LastText(element) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    // Keeps the run of spaces touching an offset rendered, as browsers do while typing: no two
    // ordinary spaces in a row, and no ordinary space at the start or end of a line, where white
    // space collapsing would remove it. Other spaces of the run become no-break spaces.
    private void NormalizeSpaces(Text text, int offset)
    {
        if (text.ParentElement is not { } parent || EditingElements.PreservesWhiteSpace(parent) || PlaintextOnly)
        {
            return;
        }

        var data = text.Data;
        var start = Math.Clamp(offset, 0, data.Length);
        var end = start;
        while (start > 0 && IsSpace(data[start - 1]))
        {
            start--;
        }

        while (end < data.Length && IsSpace(data[end]))
        {
            end++;
        }

        if (start == end)
        {
            return;
        }

        var block = BlockOf(text);
        var atLineStart = start == 0 && !HasVisibleContentBefore(text, block);
        var atLineEnd = end == data.Length && !HasVisibleContentAfter(new DomPoint(text, data.Length), block);
        Span<char> run = end - start <= 128 ? stackalloc char[end - start] : new char[end - start];
        var next = atLineEnd ? NoBreakSpace : ' ';
        for (var i = run.Length - 1; i >= 0; i--)
        {
            run[i] = next;
            next = next == ' ' ? NoBreakSpace : ' ';
        }

        if (atLineStart && run[0] == ' ')
        {
            run[0] = NoBreakSpace;
        }

        if (!data.AsSpan(start, end - start).SequenceEqual(run))
        {
            transaction.ReplaceText(text, start, end - start, run.ToString());
        }
    }

    private static bool HasVisibleContentBefore(Text text, Element block)
    {
        for (Node? current = text; current is not null && !ReferenceEquals(current, block); current = current.ParentNode)
        {
            for (var previous = current.PreviousSibling; previous is not null; previous = previous.PreviousSibling)
            {
                switch (previous)
                {
                    case Text t when !IsAllCollapsible(t.Data):
                        return !IsSpace(t.Data[^1]) || t.Data[^1] == NoBreakSpace;
                    case Element element when EditingElements.IsBlock(element) || element.LocalName == "br":
                        return false;
                    case Element element when EditingElements.IsAtomic(element):
                        return true;
                    case Element element when EditingElements.IsRendered(element) && HasVisibleContent(element):
                        return true;
                }
            }
        }

        return false;
    }

    private static bool IsSpace(char c) => c is ' ' or NoBreakSpace;

    private static bool IsCollapsible(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    private static bool IsAllCollapsible(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (!IsCollapsible(c))
            {
                return false;
            }
        }

        return true;
    }
}
