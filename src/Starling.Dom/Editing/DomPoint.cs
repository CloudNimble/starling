// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>DOM §5.2 boundary point: a node and an offset into it.</summary>
public readonly record struct DomPoint(Node Node, int Offset)
{
    /// <summary>DOM §5.2 position of a boundary point relative to another: negative when
    /// <paramref name="a"/> comes first, zero when equal, positive when after. Points in
    /// different trees compare as before.</summary>
    public static int Compare(DomPoint a, DomPoint b)
    {
        if (ReferenceEquals(a.Node, b.Node))
        {
            return a.Offset.CompareTo(b.Offset);
        }

        var depthA = Depth(a.Node);
        var depthB = Depth(b.Node);
        Node nodeA = a.Node;
        Node nodeB = b.Node;
        Node? childA = null;
        Node? childB = null;
        while (depthA > depthB)
        {
            childA = nodeA;
            nodeA = nodeA.ParentNode!;
            depthA--;
        }

        while (depthB > depthA)
        {
            childB = nodeB;
            nodeB = nodeB.ParentNode!;
            depthB--;
        }

        if (ReferenceEquals(nodeA, nodeB))
        {
            // One node is an ancestor of the other.
            if (childA is not null)
            {
                return DomRange.IndexOf(childA) < b.Offset ? -1 : 1;
            }

            return a.Offset <= DomRange.IndexOf(childB!) ? -1 : 1;
        }

        while (!ReferenceEquals(nodeA.ParentNode, nodeB.ParentNode))
        {
            nodeA = nodeA.ParentNode!;
            nodeB = nodeB.ParentNode!;
        }

        if (nodeA.ParentNode is null)
        {
            return -1;
        }

        for (var sibling = nodeA.NextSibling; sibling is not null; sibling = sibling.NextSibling)
        {
            if (ReferenceEquals(sibling, nodeB))
            {
                return -1;
            }
        }

        return 1;
    }

    /// <summary>The point just before <paramref name="node"/> in its parent.</summary>
    public static DomPoint Before(Node node) => new(node.ParentNode!, DomRange.IndexOf(node));

    /// <summary>The point just after <paramref name="node"/> in its parent.</summary>
    public static DomPoint After(Node node) => new(node.ParentNode!, DomRange.IndexOf(node) + 1);

    private static int Depth(Node node)
    {
        var depth = 0;
        for (var current = node.ParentNode; current is not null; current = current.ParentNode)
        {
            depth++;
        }

        return depth;
    }
}
