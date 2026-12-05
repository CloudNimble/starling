// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The live <c>childNodes</c> list of one node. The node reports each
/// child list change, so reads between changes reuse one snapshot, and the
/// length and the first and last child need no snapshot at all.</summary>
internal sealed class ChildNodeList : DomNodeList
{
    private readonly Node _parent;
    private Node[]? _items;
    private int _count;

    internal ChildNodeList(Node parent, int count)
    {
        _parent = parent;
        _count = count;
    }

    public override IReadOnlyList<Node> Items => _items ??= [.. _parent.ChildNodes];

    public override int Length => _count;

    public override Node? Item(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            return null;
        }

        if (_items is null)
        {
            if (index == 0)
            {
                return _parent.FirstChild;
            }

            if (index == _count - 1)
            {
                return _parent.LastChild;
            }
        }

        return Items[index];
    }

    internal void ChildAdded()
    {
        _count++;
        _items = null;
    }

    internal void ChildRemoved()
    {
        _count--;
        _items = null;
    }
}
