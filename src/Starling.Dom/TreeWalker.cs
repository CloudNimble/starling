// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public sealed class TreeWalker : Traversal
{
    public Node CurrentNode
    {
        get; set;
    }

    public TreeWalker(Node root, uint whatToShow, Func<Node, FilterResult>? filter) : base(root, whatToShow, filter)
    {
        CurrentNode = root;
    }

    /// <summary>§6.2.2 — "traverse children" algorithm.
    /// <paramref name="first"/> true → firstChild, false → lastChild.</summary>
    private Node? TraverseChildren(bool first)
    {
        var node = CurrentNode;
        node = first ? node.FirstChild : node.LastChild;
        while (node is not null)
        {
            var result = ApplyFilter(node);
            if (result == FilterResult.Accept)
            {
                CurrentNode = node;
                return node;
            }
            if (result == FilterResult.Skip)
            {
                var child = first ? node.FirstChild : node.LastChild;
                if (child is not null)
                {
                    node = child;
                    continue;
                }
            }
            // REJECT or SKIP with no children: back up
            while (node is not null)
            {
                var sibling = first ? node.NextSibling : node.PreviousSibling;
                if (sibling is not null)
                {
                    node = sibling;
                    break;
                }
                var parent = node.ParentNode;
                if (parent is null || ReferenceEquals(parent, Root) || ReferenceEquals(parent, CurrentNode))
                {
                    return null;
                }

                node = parent;
            }
        }
        return null;
    }

    /// <summary>§6.2.2 — "traverse siblings" algorithm.
    /// <paramref name="next"/> true → nextSibling, false → previousSibling.</summary>
    private Node? TraverseSiblings(bool next)
    {
        var node = CurrentNode;
        if (ReferenceEquals(node, Root))
        {
            return null;
        }

        while (true)
        {
            var sibling = next ? node.NextSibling : node.PreviousSibling;
            while (sibling is not null)
            {
                node = sibling;
                var result = ApplyFilter(node);
                if (result == FilterResult.Accept)
                {
                    CurrentNode = node;
                    return node;
                }
                sibling = (result != FilterResult.Reject) ? (next ? node.FirstChild : node.LastChild) : null;
                if (sibling is null)
                {
                    sibling = next ? node.NextSibling : node.PreviousSibling;
                }
            }

            node = node.ParentNode!;
            if (node is null || ReferenceEquals(node, Root))
            {
                return null;
            }

            if (ApplyFilter(node) == FilterResult.Accept)
            {
                return null;
            }
        }
    }

    //  Public traversal entry points

    public Node? ParentNode()
    {
        // §6.2.2 traverse parent: start from currentNode, while not root walk up.
        var node = CurrentNode;
        while (!ReferenceEquals(node, Root))
        {
            node = node.ParentNode!;
            if (node is null)
            {
                return null;
            }

            if (ApplyFilter(node) == FilterResult.Accept)
            {
                CurrentNode = node;
                return node;
            }
        }
        return null;
    }

    public Node? FirstChild() => TraverseChildren(true);
    public Node? LastChild() => TraverseChildren(false);
    public Node? NextSibling() => TraverseSiblings(true);
    public Node? PreviousSibling() => TraverseSiblings(false);

    public Node? NextNode()
    {
        var node = CurrentNode;
        var result = FilterResult.Accept;
        while (true)
        {
            while (result != FilterResult.Reject && node.FirstChild is not null)
            {
                node = node.FirstChild;
                result = ApplyFilter(node);
                if (result == FilterResult.Accept)
                {
                    CurrentNode = node;
                    return node;
                }
            }
            Node? next = null;
            for (var tmp = node; tmp is not null; tmp = tmp.ParentNode)
            {
                if (ReferenceEquals(tmp, Root))
                {
                    return null;
                }

                if (tmp.NextSibling is not null)
                {
                    next = tmp.NextSibling;
                    break;
                }
            }
            if (next is null)
            {
                return null;
            }

            node = next;
            result = ApplyFilter(node);
            if (result == FilterResult.Accept)
            {
                CurrentNode = node;
                return node;
            }
        }
    }

    public Node? PreviousNode()
    {
        var node = CurrentNode;
        while (!ReferenceEquals(node, Root))
        {
            Node? sibling = node.PreviousSibling;
            while (sibling is not null)
            {
                node = sibling;
                var result = ApplyFilter(node);
                while (result != FilterResult.Reject && node.LastChild is not null)
                {
                    node = node.LastChild;
                    result = ApplyFilter(node);
                }
                if (result == FilterResult.Accept)
                {
                    CurrentNode = node;
                    return node;
                }
                sibling = node.PreviousSibling;
            }
            if (ReferenceEquals(node, Root))
            {
                return null;
            }

            node = node.ParentNode!;
            if (node is null)
            {
                return null;
            }

            if (ApplyFilter(node) == FilterResult.Accept)
            {
                CurrentNode = node;
                return node;
            }
        }
        return null;
    }
}
